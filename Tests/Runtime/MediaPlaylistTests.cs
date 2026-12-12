using System;
using System.Collections;
using System.Collections.Generic;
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
    /// MediaPlaylist가 영상을 차례로·반복 재생하고 크로스페이드하는지 FFmpeg 백엔드로 검증(첫 그림을 그리는 때는 Unity 백엔드로도 검증).
    /// <para>
    /// 시험 영상은 Tests/Runtime/Media~/make-test-media.sh 로 만든 프레임 번호 그림(128×64, 30fps, 3초)이다.
    /// </para>
    /// </summary>
    public class MediaPlaylistTests
    {
        private const string FirstFile = "frame_index_h264.mp4";
        private const string SecondFile = "frame_index_hevc.mp4";
        private const float WaitSeconds = 10f;

        private readonly List<int> _started = new List<int>();
        private GameObject _go;
        private MediaPlaylist _playlist;
        private IDisposable _subscription;
        private int _savedTargetFrameRate;
        private int _savedVSyncCount;

        /// <summary>
        /// 네이티브 DLL을 쓸 수 없으면 건너뛰고, 재생 목록을 만들어 60fps로 묶음.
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
            _started.Clear();
            _go = new GameObject("MediaPlaylistTests");
            _playlist = _go.AddComponent<MediaPlaylist>();
            _subscription = _playlist.ItemStarted.Subscribe(index => _started.Add(index));
        }

        /// <summary>
        /// 프레임 설정을 되돌리고 재생 목록을 지움.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Application.targetFrameRate = _savedTargetFrameRate;
            QualitySettings.vSyncCount = _savedVSyncCount;
            if (_subscription != null) _subscription.Dispose();
            if (_go) Object.DestroyImmediate(_go);
        }

        /// <summary>
        /// 두 영상을 차례로 재생하고, 마지막 영상이 끝나면 Finished를 알려야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 영상을_차례로_재생하고_끝나면_알린다() => UniTask.ToCoroutine(async () =>
        {
            bool isFinished = false;
            using IDisposable finished = _playlist.Finished.Subscribe(_ => isFinished = true);
            _playlist.CrossfadeSeconds = 0.3f;

            Assert.IsTrue(await PlayAsync(false, FirstFile, SecondFile));
            Assert.AreEqual(0, _playlist.CurrentIndex);

            await UniTask.WaitUntil(() => isFinished).AwaitWithRealtimeTimeout(WaitSeconds, "목록이 끝나지 않음");
            CollectionAssert.AreEqual(new[] { 0, 1 }, _started);
            Assert.IsFalse(_playlist.IsPlaying);
            Assert.IsTrue(_playlist.Output, "그림을 그리지 않음");
        });

        /// <summary>
        /// Unity 백엔드로 시작해도 Output은 첫 그림이 올라온 뒤에 생겨야 함. 먼저 생기면 시작할 때 검은 그림이 한 번 보임.
        /// </summary>
        [UnityTest]
        public IEnumerator Unity_백엔드로_시작해도_검은_그림을_그리지_않는다() => UniTask.ToCoroutine(async () =>
        {
            string[] paths = { Path.Combine(MediaPlayerTests.GetMediaFolder(), FirstFile) };
            MediaOpenOptions options = new MediaOpenOptions { Backend = MediaBackendKind.UnityVideo, Muted = true };
            _playlist.PlayAsync(paths, options, false, CancellationToken.None).Forget();

            await UniTask.WaitUntil(() => _playlist.Output, PlayerLoopTiming.PostLateUpdate).AwaitWithRealtimeTimeout(WaitSeconds, "그림을 그리지 않음");
            Assert.Greater(_playlist.CurrentPlayer.TextureUpdateCount, 0, "첫 그림 전에 빈 텍스처를 그림");
            await MediaPlayerTests.WaitForPictureAsync(() => _playlist.Output);
        });

        /// <summary>
        /// 크로스페이드 중에는 두 영상이 함께 재생되고, 끝나면 앞 영상의 재생기를 닫아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 크로스페이드_중에는_두_영상을_함께_재생한다() => UniTask.ToCoroutine(async () =>
        {
            _playlist.CrossfadeSeconds = 0.5f;
            Assert.IsTrue(await PlayAsync(false, FirstFile, SecondFile));
            MediaPlayer first = _playlist.CurrentPlayer;

            await UniTask.WaitUntil(() => _playlist.IsFading).AwaitWithRealtimeTimeout(WaitSeconds, "크로스페이드를 시작하지 않음");
            Assert.AreEqual(2, _started.Count, "크로스페이드에서 다음 영상을 시작하지 않음");
            Assert.AreEqual(MediaState.Playing, first.State.CurrentValue, "크로스페이드 중에 앞 영상이 멈춤");

            await UniTask.WaitUntil(() => !_playlist.IsFading).AwaitWithRealtimeTimeout(WaitSeconds, "크로스페이드가 끝나지 않음");
            Assert.AreEqual(1, _playlist.CurrentIndex);
            Assert.AreNotEqual(first, _playlist.CurrentPlayer, "재생기를 바꾸지 않음");
            Assert.AreEqual(MediaState.Playing, _playlist.CurrentPlayer.State.CurrentValue);
            Assert.AreEqual(MediaState.Closed, first.State.CurrentValue, "앞 영상의 재생기를 닫지 않음");
        });

        /// <summary>
        /// 영상 하나를 반복하면 재생기를 번갈아 쓰며, 바뀐 직후 Output에 처음 그림이 보여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 영상_하나를_반복하면_재생기를_번갈아_처음부터_튼다() => UniTask.ToCoroutine(async () =>
        {
            _playlist.CrossfadeSeconds = 0f;
            Assert.IsTrue(await PlayAsync(true, FirstFile));
            MediaPlayer first = _playlist.CurrentPlayer;

            await UniTask.WaitUntil(() => _started.Count >= 2).AwaitWithRealtimeTimeout(WaitSeconds, "반복하지 않음");
            await UniTask.DelayFrame(2);
            CollectionAssert.AreEqual(new[] { 0, 0 }, _started);
            Assert.AreEqual(0, _playlist.CurrentIndex);
            Assert.AreNotEqual(first, _playlist.CurrentPlayer, "재생기를 번갈아 쓰지 않음");
            Assert.LessOrEqual(MediaPlayerTests.ReadFrameIndex(_playlist.Output), 10, "반복한 뒤 Output이 처음 그림이 아님");
        });

        /// <summary>
        /// 섞지 않고 넘어갈 때 다음 항목 알림(지금 재생기의 끝남 처리 안에서 나감)에서 Stop해도 예외 없이 두 재생기를 닫아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 섞지_않고_넘어가는_알림에서_Stop해도_정리된다() => UniTask.ToCoroutine(async () =>
        {
            _playlist.CrossfadeSeconds = 0f;
            using (_playlist.ItemStarted.Subscribe(index => { if (_started.Count >= 2) _playlist.Stop(); }))
            {
                Assert.IsTrue(await PlayAsync(true, FirstFile));
                await UniTask.WaitUntil(() => _started.Count >= 2).AwaitWithRealtimeTimeout(WaitSeconds, "반복하지 않음");
                await UniTask.DelayFrame(3);
            }

            Assert.IsFalse(_playlist.IsPlaying);
            AssertPlayersClosed();
        });

        /// <summary>
        /// 다음 영상을 여는 동안 꺼 두어 열기 시간 제한을 넘겨도, 켜면 그 영상으로 넘어가야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 다음_영상을_여는_중에_오래_꺼_두어도_넘어간다() => UniTask.ToCoroutine(async () =>
        {
            _playlist.CrossfadeSeconds = 0.3f;
            string[] paths = { Path.Combine(MediaPlayerTests.GetMediaFolder(), FirstFile), Path.Combine(MediaPlayerTests.GetMediaFolder(), SecondFile) };
            MediaOpenOptions options = new MediaOpenOptions { Backend = MediaBackendKind.Ffmpeg, Muted = true, OpenTimeoutSeconds = 1f };
            Assert.IsTrue(await _playlist.PlayAsync(paths, options, false, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            CollectionAssert.AreEqual(new[] { 0 }, _started, "첫 영상을 열지 못해 건너뜀");

            _go.SetActive(false);
            await UniTask.Delay(3000, DelayType.UnscaledDeltaTime);
            _go.SetActive(true);

            await UniTask.WaitUntil(() => _started.Contains(1)).AwaitWithRealtimeTimeout(WaitSeconds, "다음 영상으로 넘어가지 않음");
        });

        /// <summary>
        /// 켜진 적 없는 재생 목록이 첫 영상을 여는 중에 파괴되면, 예외 없이 false로 끝나고 알림 스트림도 끝나야 함(OnDestroy가 불리지 않음).
        /// </summary>
        [UnityTest]
        public IEnumerator 켜진_적_없는_재생_목록이_여는_중에_파괴되면_예외_없이_끝난다() => UniTask.ToCoroutine(async () =>
        {
            GameObject inactive = new GameObject("NeverEnabledPlaylist");
            inactive.SetActive(false);
            MediaPlaylist playlist = inactive.AddComponent<MediaPlaylist>();
            bool isStartedCompleted = false;
            bool isFinishedCompleted = false;
            using IDisposable started = playlist.ItemStarted.Subscribe(_ => { }, _ => isStartedCompleted = true);
            using IDisposable finished = playlist.Finished.Subscribe(_ => { }, _ => isFinishedCompleted = true);
            try
            {
                string[] paths = { Path.Combine(MediaPlayerTests.GetMediaFolder(), FirstFile), Path.Combine(MediaPlayerTests.GetMediaFolder(), SecondFile) };
                MediaOpenOptions options = new MediaOpenOptions { Backend = MediaBackendKind.Ffmpeg, Muted = true };
                UniTask<bool> playing = playlist.PlayAsync(paths, options, true, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
                await UniTask.Yield();
                Object.Destroy(inactive);
                Assert.IsFalse(await playing);
                Assert.IsTrue(isStartedCompleted, "ItemStarted 스트림이 끝나지 않음");
                Assert.IsTrue(isFinishedCompleted, "Finished 스트림이 끝나지 않음");
            }
            finally
            {
                if (inactive) Object.DestroyImmediate(inactive);
            }
        });

        /// <summary>
        /// 열지 못하는 항목은 건너뛰고 다음 항목부터 재생해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열지_못하는_항목은_건너뛴다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await PlayAsync(false, "missing_movie.mp4", FirstFile));

            CollectionAssert.AreEqual(new[] { 1 }, _started);
            Assert.AreEqual(1, _playlist.CurrentIndex);
        });

        /// <summary>
        /// 열 수 있는 항목이 없으면 false를 돌려줘야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열_수_있는_항목이_없으면_false다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsFalse(await PlayAsync(true, "missing_movie.mp4"));

            Assert.IsFalse(_playlist.IsPlaying);
            Assert.AreEqual(-1, _playlist.CurrentIndex);
            CollectionAssert.IsEmpty(_started);
        });

        /// <summary>
        /// Stop하면 재생을 멈추고 두 재생기를 닫아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator Stop하면_두_재생기를_닫는다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await PlayAsync(true, FirstFile, SecondFile));
            await UniTask.Delay(TimeSpan.FromSeconds(0.5), DelayType.Realtime);

            _playlist.Stop();
            await UniTask.DelayFrame(2);

            Assert.IsFalse(_playlist.IsPlaying);
            AssertPlayersClosed();
        });

        /// <summary>
        /// 크로스페이드 중에 Stop하면 섞기를 끝내고 두 재생기를 닫으며, 그 뒤로 알림이 오지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 크로스페이드_중에_Stop하면_섞기를_끝낸다() => UniTask.ToCoroutine(async () =>
        {
            _playlist.CrossfadeSeconds = 0.5f;
            Assert.IsTrue(await PlayAsync(true, FirstFile, SecondFile));
            await UniTask.WaitUntil(() => _playlist.IsFading).AwaitWithRealtimeTimeout(WaitSeconds, "크로스페이드를 시작하지 않음");
            int startedCount = _started.Count;

            _playlist.Stop();
            await UniTask.Delay(TimeSpan.FromSeconds(0.6), DelayType.Realtime);

            Assert.IsFalse(_playlist.IsFading);
            Assert.IsFalse(_playlist.IsPlaying);
            Assert.AreEqual(startedCount, _started.Count, "Stop 뒤에 다음 영상을 알림");
            AssertPlayersClosed();
        });

        /// <summary>
        /// 재생을 시작한 뒤 넘긴 토큰을 취소하면 Stop처럼 멈추고 두 재생기를 닫아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 재생_중에_토큰을_취소하면_멈춘다() => UniTask.ToCoroutine(async () =>
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            Assert.IsTrue(await PlayAsync(true, cts.Token, FirstFile, SecondFile));
            await UniTask.Delay(TimeSpan.FromSeconds(0.3), DelayType.Realtime);

            cts.Cancel();
            await UniTask.DelayFrame(3);

            Assert.IsFalse(_playlist.IsPlaying);
            Assert.AreEqual(-1, _playlist.CurrentIndex);
            AssertPlayersClosed();
        });

        /// <summary>
        /// 첫 목록을 여는 중에 다른 목록을 재생하면 앞 호출은 false, 뒤 목록만 재생해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 여는_중에_다시_재생하면_뒤_목록만_재생한다() => UniTask.ToCoroutine(async () =>
        {
            UniTask<bool> firstPlay = PlayAsync(false, FirstFile);
            // 뒤 목록은 앞 항목을 건너뛰므로 시작 번호(1)로 어느 목록이 재생됐는지 구분함.
            UniTask<bool> secondPlay = PlayAsync(false, "missing_movie.mp4", SecondFile);
            (bool isFirstPlaying, bool isSecondPlaying) = await UniTask.WhenAll(firstPlay, secondPlay);

            Assert.IsFalse(isFirstPlaying, "앞 호출이 재생을 알림");
            Assert.IsTrue(isSecondPlaying);
            await UniTask.DelayFrame(2);
            CollectionAssert.AreEqual(new[] { 1 }, _started);
            Assert.AreEqual(1, _playlist.CurrentIndex);
            Assert.AreEqual(MediaState.Playing, _playlist.CurrentPlayer.State.CurrentValue);
        });

        /// <summary>
        /// 재생 목록의 자식 재생기 두 개가 모두 닫혔는지 확인함.
        /// </summary>
        private void AssertPlayersClosed()
        {
            MediaPlayer[] players = _go.GetComponentsInChildren<MediaPlayer>();
            Assert.AreEqual(2, players.Length, "재생기가 두 개가 아님");
            foreach (MediaPlayer player in players)
            {
                Assert.AreEqual(MediaState.Closed, player.State.CurrentValue, $"{player.name} 이 닫히지 않음");
            }
        }

        /// <summary>
        /// 시험 영상 목록을 FFmpeg 백엔드로 재생함.
        /// </summary>
        private UniTask<bool> PlayAsync(bool loop, params string[] files) => PlayAsync(loop, CancellationToken.None, files);

        /// <summary>
        /// 시험 영상 목록을 FFmpeg 백엔드로, 넘긴 토큰으로 재생함.
        /// </summary>
        private UniTask<bool> PlayAsync(bool loop, CancellationToken cancellationToken, params string[] files)
        {
            string[] paths = new string[files.Length];
            for (int i = 0; i < files.Length; i++) paths[i] = Path.Combine(MediaPlayerTests.GetMediaFolder(), files[i]);
            MediaOpenOptions options = new MediaOpenOptions { Backend = MediaBackendKind.Ffmpeg, Muted = true };
            return _playlist.PlayAsync(paths, options, loop, cancellationToken).AwaitWithRealtimeTimeout(WaitSeconds);
        }
    }
}
