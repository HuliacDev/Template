using System;
using System.Collections;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;
using HuliacDev.Video;
using Object = UnityEngine.Object;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 재생기의 부가 기능(재생 통계, 프레임 추출, 외부 시계 동기화)을 FFmpeg 백엔드로 검증.
    /// <para>
    /// 시험 영상은 Tests/Runtime/Media~/make-test-media.sh 로 만든 프레임 번호 그림(128×64, 30fps, 90프레임)이다.
    /// </para>
    /// </summary>
    public class MoviePlayerFeatureTests
    {
        private const string H264File = "frame_index_h264.mp4";
        private const string AlphaFile = "frame_index_vp9_alpha.webm";
        private const float WaitSeconds = 10f;
        private const int VideoWidth = 128;
        private const int VideoHeight = 64;
        // 프레임 번호의 7번 비트 막대 가운데(90프레임 영상에서 늘 검음)
        private const int AlwaysBlackColumnX = 7 * 16 + 8;
        // 알파 확인 위치: 왼쪽(불투명)과 오른쪽(투명) 막대 가운데
        private const int OpaqueX = 24;
        private const int TransparentX = 104;

        private GameObject _go;
        private MoviePlayer _player;
        private int _savedTargetFrameRate;
        private int _savedVSyncCount;

        /// <summary>
        /// 네이티브 DLL을 쓸 수 없으면 건너뛰고, 재생기를 만들어 60fps로 묶음.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            // Ignore 해도 TearDown 이 돌므로 되돌릴 값을 먼저 저장함.
            _savedTargetFrameRate = Application.targetFrameRate;
            _savedVSyncCount = QualitySettings.vSyncCount;
            if (!FfmpegNative.IsAvailable) Assert.Ignore(FfmpegNative.UnavailableReason);

            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            _go = new GameObject("MoviePlayerFeatureTests");
            _player = _go.AddComponent<MoviePlayer>();
        }

        /// <summary>
        /// 프레임 설정을 되돌리고 재생기를 지움.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Application.targetFrameRate = _savedTargetFrameRate;
            QualitySettings.vSyncCount = _savedVSyncCount;
            if (_go) Object.DestroyImmediate(_go);
        }

        /// <summary>
        /// 재생하면 올라온 그림 수와 초당 그림 수를 세고, 앞으로 탐색한 것은 건너뛴 프레임으로 세지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 재생하면_통계가_올라온_그림을_세고_탐색은_건너뜀으로_보지_않는다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(H264File, true), _player.LastError);
            Assert.AreEqual(0, _player.Statistics.PresentedFrames, "재생 전에 그림을 셈");

            _player.Play();
            // 초당 그림 수는 1초 구간마다 정해지므로 두 번째 구간까지 기다림(첫 구간은 시작 지연이 섞임).
            await UniTask.Delay(TimeSpan.FromSeconds(2.2), DelayType.Realtime);
            MovieStatistics played = _player.Statistics;
            Assert.Greater(played.PresentedFrames, 40, "2.2초 동안 올라온 그림이 너무 적음");
            Assert.That(played.MeasuredFrameRate, Is.InRange(20d, 40d), "30fps 영상의 초당 그림 수가 다름");

            long skippedBefore = played.SkippedFrames;
            long target = Math.Min(_player.CurrentFrame + 20, 88);
            Assert.IsTrue(await _player.SeekToFrameAsync(target, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), "탐색이 끝나지 않음");
            await UniTask.Delay(TimeSpan.FromSeconds(0.3), DelayType.Realtime);
            // 탐색으로 넘어간 20프레임 가까이는 세지 않음(프레임 시간이 흔들려 몇 장 건너뛰는 것은 허용).
            Assert.Less(_player.Statistics.SkippedFrames - skippedBefore, 5, "탐색으로 넘어간 프레임을 건너뜀으로 셈");

            _player.ResetStatistics();
            Assert.AreEqual(0, _player.Statistics.PresentedFrames);
            Assert.AreEqual(0, _player.Statistics.SkippedFrames);
        });

        /// <summary>
        /// 프레임을 추출하면 그 프레임 그림이 위아래 바로 선 Texture2D로 나와야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 프레임을_추출하면_그_그림이_바로_선_Texture2D로_나온다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(H264File, false), _player.LastError);

            Texture2D frame = await _player.ExtractFrameAsync(37, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
            Assert.IsNotNull(frame, "추출한 그림이 없음");
            try
            {
                Assert.AreEqual(VideoWidth, frame.width);
                Assert.AreEqual(VideoHeight, frame.height);
                Assert.AreEqual(37, MoviePlayerTests.DecodeFrameIndex(frame), "추출한 그림의 프레임 번호가 다름");
                Assert.Greater(frame.GetPixel(AlwaysBlackColumnX, VideoHeight - 4).grayscale, 0.5f, "위쪽 줄이 흰색이 아님(뒤집힘)");
                Assert.Less(frame.GetPixel(AlwaysBlackColumnX, 4).grayscale, 0.5f, "아래쪽 줄이 흰색임(뒤집힘)");
            }
            finally
            {
                Object.DestroyImmediate(frame);
            }
        });

        /// <summary>
        /// 알파 영상의 그림을 읽으면 투명한 부분이 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 알파_영상의_그림을_읽으면_투명한_부분이_남는다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(AlphaFile, false), _player.LastError);
            Assert.IsTrue(await _player.SeekToFrameAsync(20, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));

            Texture2D frame = await _player.CaptureFrameAsync(CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
            Assert.IsNotNull(frame, "읽은 그림이 없음");
            try
            {
                Assert.AreEqual(20, MoviePlayerTests.DecodeFrameIndex(frame));
                Assert.Greater(frame.GetPixel(OpaqueX, VideoHeight / 2).a, 0.9f, "불투명해야 할 왼쪽이 투명함");
                Assert.Less(frame.GetPixel(TransparentX, VideoHeight / 2).a, 0.1f, "투명해야 할 오른쪽이 불투명함");
            }
            finally
            {
                Object.DestroyImmediate(frame);
            }
        });

        /// <summary>
        /// 열지 않았으면 그림을 읽지 못하고 null이어야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열지_않았으면_그림을_읽지_않는다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsNull(await _player.CaptureFrameAsync(CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            Assert.IsNull(await _player.ExtractFrameAsync(10, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
        });

        /// <summary>
        /// 외부 시계와 크게 어긋나면 탐색해서 맞춰야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 외부_시계와_크게_어긋나면_탐색해서_맞춘다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(H264File, true), _player.LastError);
            _player.Play();
            float start = Time.realtimeSinceStartup;
            const double offset = 1.2;

            double drift = await FollowClockAsync(() => offset + Time.realtimeSinceStartup - start, 2f);

            Assert.Less(Math.Abs(drift), 0.12, $"외부 시계와 {drift:F3}초 어긋남");
        });

        /// <summary>
        /// 외부 시계와 조금 어긋나면 탐색하지 않고 배속으로 맞춰야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 외부_시계와_조금_어긋나면_배속으로_맞춘다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(H264File, true), _player.LastError);
            int seeks = 0;
            using IDisposable subscription = _player.Events.Subscribe(e =>
            {
                if (e.Type == MovieEventType.StartedSeeking) seeks++;
            });
            _player.Play();
            float start = Time.realtimeSinceStartup;
            // 재생 시작 지연이 더해져도 탐색 기준(0.5초)에 닿지 않게 작게 둠.
            const double offset = 0.15;

            double drift = await FollowClockAsync(() => offset + Time.realtimeSinceStartup - start, 4f);

            Assert.Less(Math.Abs(drift), 0.12, $"외부 시계와 {drift:F3}초 어긋남");
            Assert.AreEqual(0, seeks, "조금 어긋났는데 탐색함");
        });

        /// <summary>
        /// seconds 동안 매 프레임 외부 시계를 넘긴 뒤, 반복 영상 기준으로 마지막 어긋남(외부 시계 − 보이는 그림 시각)을 돌려줌.
        /// </summary>
        private async UniTask<double> FollowClockAsync(Func<double> clock, float seconds)
        {
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < seconds)
            {
                _player.SyncToTime(clock());
                await UniTask.Yield();
            }

            double duration = _player.Info.Duration;
            double drift = clock() % duration - _player.CurrentTime;
            if (drift > duration * 0.5) drift -= duration;
            else if (drift < -duration * 0.5) drift += duration;
            return drift;
        }

        /// <summary>
        /// FFmpeg 백엔드로 시험 영상을 엶.
        /// </summary>
        private UniTask<bool> OpenAsync(string file, bool loop)
        {
            MovieOpenOptions options = new MovieOpenOptions { Backend = MovieBackendKind.Ffmpeg, Muted = true, Loop = loop };
            string path = Path.Combine(MoviePlayerTests.GetMediaFolder(), file);
            return _player.OpenAsync(path, options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
        }
    }
}
