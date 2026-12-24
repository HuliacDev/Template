using System.Collections;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using HuliacDev.Video;

namespace HuliacDev.Tests
{
    /// <summary>
    /// FFmpeg 백엔드가 코덱·화소 형식마다 정확한 프레임과 알파를 그리는지 검증.
    /// <para>
    /// 시험 영상은 Tests/Runtime/Media~/make-test-media.sh 로 만든 같은 그림(프레임 번호 막대)을 코덱만 바꿔 담았다.
    /// 알파가 있는 영상은 왼쪽 64픽셀만 불투명하고 오른쪽은 투명하다.
    /// </para>
    /// </summary>
    public class MediaPlayerCodecTests
    {
        private const float WaitSeconds = 10f;
        private const int VideoWidth = 128;
        private const int VideoHeight = 64;
        private const int FrameCount = 90;
        // 알파 확인 위치: 왼쪽(불투명)과 오른쪽(투명) 막대 가운데
        private const int OpaqueX = 24;
        private const int TransparentX = 104;

        private static readonly string[] AllFiles =
        {
            "frame_index_h264.mp4",
            "frame_index_hevc.mp4",
            "frame_index_av1.mp4",
            "frame_index_vp9_10bit.webm",
            "frame_index_vp8_alpha.webm",
            "frame_index_vp9_alpha.webm",
            "frame_index_prores4444.mov",
            "frame_index_hap.mov",
            "frame_index_hap_alpha.mov",
            "frame_index_hap_q.mov",
            "frame_index_hap_chunks.mov",
            "frame_index_hap_raw.mov",
        };

        // 1024x512로 키운 시험 영상(같은 그림을 8배로). GPU 디코더의 최소 크기를 넘고, HAP 청크를 여러 스레드로 나눠 푸는 크기임
        private const int LargeWidth = 1024;
        private const int LargeHeight = 512;
        private const string LargeH264File = "frame_index_h264_1024.mp4";
        private const string LargeHevc10File = "frame_index_hevc10_1024.mp4";
        private const string LargeHapChunksFile = "frame_index_hap_chunks_1024.mov";

        private static readonly string[] AlphaFiles =
        {
            "frame_index_vp8_alpha.webm",
            "frame_index_vp9_alpha.webm",
            "frame_index_prores4444.mov",
            "frame_index_hap_alpha.mov",
        };

        private GameObject _go;
        private MediaPlayer _player;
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
            _go = new GameObject("MediaPlayerCodecTests");
            _player = _go.AddComponent<MediaPlayer>();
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
        /// 디코딩해 둔 그림보다 멀리 앞으로 건너뛰어도(1초 안쪽) 목표 그림이 정확히 그려지고, 이어서 재생하면 다음 그림으로 넘어가야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 앞으로_조금씩_건너뛰어도_그_프레임이_보인다([ValueSource(nameof(AllFiles))] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file), _player.LastError);
            foreach (long target in new long[] { 2, 6, 15, 27, 52, 53, 80 })
            {
                Assert.IsTrue(await _player.SeekToFrameAsync(target, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), $"{target} 탐색이 끝나지 않음");
                Assert.AreEqual(target, _player.CurrentFrame);
                Assert.AreEqual(target, MediaPlayerTests.ReadFrameIndex(_player.Texture), $"{target} 탐색 뒤 보이는 그림이 다름");
            }

            Assert.IsTrue(await _player.SeekToFrameAsync(30, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            _player.Play();
            await UniTask.WaitUntil(() => _player.CurrentFrame > 32).AwaitWithRealtimeTimeout(WaitSeconds, "탐색 뒤 재생이 이어지지 않음");
        });

        /// <summary>
        /// 탐색이 끝나기 전에 앞뒤로 여러 번 옮겨도(재생 막대 끌기) 마지막에 요청한 그림이 보여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 앞뒤로_빠르게_옮겨도_마지막_요청한_그림이_보인다([Values("frame_index_h264.mp4", "frame_index_vp9_alpha.webm", "frame_index_hap.mov", LargeHapChunksFile)] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file), _player.LastError);
            System.Random random = new System.Random(7);
            long target = 0;
            for (int i = 0; i < 60; i++)
            {
                int moves = random.Next(0, 4);
                for (int m = 0; m < moves; m++)
                {
                    target = System.Math.Clamp(target + random.Next(-18, 23), 0, FrameCount - 1);
                    _player.SeekToFrameAsync(target, CancellationToken.None).Forget();
                    await UniTask.Yield();
                }

                target = System.Math.Clamp(target + random.Next(-12, 6), 0, FrameCount - 1);
                Assert.IsTrue(await _player.SeekToFrameAsync(target, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), $"{target} 탐색이 끝나지 않음");
                Assert.AreEqual(target, MediaPlayerTests.ReadFrameIndex(_player.Texture), $"{i}번째: {target} 탐색 뒤 보이는 그림이 다름");
            }
        });

        /// <summary>
        /// 화면이 따라갈 수 있는 것보다 빠른 배속에서도 그림이 뒤로 가지 않고 끝까지 가야 함(지난 그림은 버리고 가장 늦은 그림을 보임).
        /// </summary>
        [UnityTest]
        public IEnumerator 아주_빠른_배속에서도_그림이_앞으로만_간다([Values("frame_index_h264.mp4", "frame_index_vp9_alpha.webm", "frame_index_hap.mov", LargeHapChunksFile)] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file), _player.LastError);
            _player.PlaybackRate = 12f;
            _player.Play();
            long previous = -1;
            int changes = 0;
            float deadline = Time.realtimeSinceStartup + WaitSeconds;
            while (_player.State.CurrentValue == MediaState.Playing && Time.realtimeSinceStartup < deadline)
            {
                long frame = _player.CurrentFrame;
                Assert.GreaterOrEqual(frame, previous, "그림이 뒤로 감");
                if (frame != previous) changes++;
                previous = frame;
                await UniTask.Yield();
            }

            Assert.AreEqual(MediaState.Finished, _player.State.CurrentValue, "끝까지 재생하지 못함");
            await UniTask.WaitUntil(() => _player.CurrentFrame == FrameCount - 1).AwaitWithRealtimeTimeout(WaitSeconds, "마지막 그림이 올라오지 않음");
            await UniTask.DelayFrame(2);
            Assert.AreEqual(FrameCount - 1, MediaPlayerTests.ReadFrameIndex(_player.Texture), "보이는 마지막 그림이 다름");
            Assert.Greater(changes, 3, "재생 중 그림이 바뀌지 않음");
        });

        /// <summary>
        /// 코덱마다 영상 정보가 맞고, 탐색한 프레임이 정확히 그려져야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 코덱마다_탐색한_프레임이_정확히_보인다([ValueSource(nameof(AllFiles))] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file), _player.LastError);

            Assert.AreEqual(MediaBackendKind.Ffmpeg, _player.ActiveBackend);
            Assert.AreEqual(VideoWidth, _player.Info.Width);
            Assert.AreEqual(VideoHeight, _player.Info.Height);
            Assert.AreEqual(FrameCount, _player.Info.FrameCount);

            foreach (long target in new long[] { 37, 89, 5 })
            {
                Assert.IsTrue(await _player.SeekToFrameAsync(target, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), $"{target} 탐색이 끝나지 않음");
                Assert.AreEqual(target, _player.CurrentFrame);
                Assert.AreEqual(target, MediaPlayerTests.ReadFrameIndex(_player.Texture), $"{target} 탐색 뒤 보이는 그림이 다름");
            }
        });

        /// <summary>
        /// 하드웨어 디코딩을 켜고 열어도 코덱마다 탐색한 프레임이 정확히 그려져야 함. GPU가 풀지 못하는 영상(작은 크기·알파·HAP 등)은
        /// 소프트웨어 디코딩으로 열리므로 어느 쪽으로 열렸는지는 로그로만 남김.
        /// </summary>
        [UnityTest]
        public IEnumerator 하드웨어_디코딩을_켜도_탐색한_프레임이_정확히_보인다([ValueSource(nameof(AllFiles))] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file, true), _player.LastError);

            Debug.Log($"[MediaPlayerCodecTests] {file}: hardware decoding {(_player.IsHardwareDecoding ? "on" : "off (software)")}");
            Assert.AreEqual(VideoWidth, _player.Info.Width);
            Assert.AreEqual(VideoHeight, _player.Info.Height);
            Assert.AreEqual(FrameCount, _player.Info.FrameCount);

            foreach (long target in new long[] { 37, 89, 5 })
            {
                Assert.IsTrue(await _player.SeekToFrameAsync(target, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), $"{target} 탐색이 끝나지 않음");
                Assert.AreEqual(target, _player.CurrentFrame);
                Assert.AreEqual(target, MediaPlayerTests.ReadFrameIndex(_player.Texture), $"{target} 탐색 뒤 보이는 그림이 다름");
            }
        });

        /// <summary>
        /// 하드웨어 디코딩을 켜고 열어도 알파 영상은 소프트웨어 디코딩으로 열리고 알파가 있다고 알려야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 하드웨어_디코딩을_켜도_알파_영상은_소프트웨어로_열린다([ValueSource(nameof(AlphaFiles))] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file, true), _player.LastError);

            Assert.IsFalse(_player.IsHardwareDecoding, "알파 영상이 하드웨어 디코딩으로 열림");
            Assert.IsTrue(_player.TextureLayout.HasAlpha, "알파가 있다고 알리지 않음");
        });

        /// <summary>
        /// Direct3D 11에서 H.264는 하드웨어 디코딩(NV12)으로 열리고, 탐색한 프레임과 재생 중 그림이 정확해야 함.
        /// H.264 디코더가 없는 GPU(가상 머신의 기본 어댑터 등)에서는 실패함: 하드웨어 경로가 조용히 꺼지는 것을 잡으려는 것.
        /// </summary>
        [UnityTest]
        public IEnumerator H264는_하드웨어_디코딩으로_열리고_프레임이_정확하다() => UniTask.ToCoroutine(async () =>
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11) Assert.Ignore("Direct3D 11이 아님");

            Assert.IsTrue(await OpenAsync(LargeH264File, true), _player.LastError);
            Assert.IsTrue(_player.IsHardwareDecoding, "하드웨어 디코딩으로 열리지 않음");
            await AssertLargeFramesAsync();
        });

        /// <summary>
        /// 10비트 HEVC는 하드웨어 디코딩(P010)으로 열려도 프레임이 정확해야 함. GPU가 10비트 HEVC를 풀지 못하면 건너뜀.
        /// </summary>
        [UnityTest]
        public IEnumerator HEVC_10비트는_하드웨어_디코딩으로_열려도_프레임이_정확하다() => UniTask.ToCoroutine(async () =>
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11) Assert.Ignore("Direct3D 11이 아님");

            Assert.IsTrue(await OpenAsync(LargeHevc10File, true), _player.LastError);
            if (!_player.IsHardwareDecoding) Assert.Ignore("이 GPU는 10비트 HEVC를 하드웨어로 풀지 못함");

            await AssertLargeFramesAsync();
        });

        /// <summary>
        /// 같은 영상을 소프트웨어로 열어도 정확해야 함(하드웨어 시험 영상 자체의 확인).
        /// </summary>
        [UnityTest]
        public IEnumerator 큰_시험_영상은_소프트웨어_디코딩으로도_프레임이_정확하다([Values(LargeH264File, LargeHevc10File)] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file), _player.LastError);
            Assert.IsFalse(_player.IsHardwareDecoding);
            await AssertLargeFramesAsync();
        });

        /// <summary>
        /// 청크를 여러 스레드로 나눠 푸는 크기의 HAP도 탐색한 프레임과 재생 중 그림이 정확해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 청크로_나뉜_큰_HAP은_프레임이_정확하다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(LargeHapChunksFile), _player.LastError);
            await AssertLargeFramesAsync();
        });

        /// <summary>
        /// 알파가 있는 영상은 투명 부분이 그대로 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 알파_영상은_투명한_부분이_남는다([ValueSource(nameof(AlphaFiles))] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file), _player.LastError);
            Assert.IsTrue(await _player.SeekToFrameAsync(20, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));

            Assert.IsTrue(_player.TextureLayout.HasAlpha, "알파가 있다고 알리지 않음");
            Texture texture = _player.Texture;
            RenderTexture rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(texture, rt);
            Texture2D pixels = MediaPlayerTests.ReadPixels(rt);
            RenderTexture.ReleaseTemporary(rt);
            try
            {
                int y = VideoHeight / 2;
                Assert.Greater(pixels.GetPixel(OpaqueX, y).a, 0.9f, "불투명해야 할 왼쪽이 투명함");
                Assert.Less(pixels.GetPixel(TransparentX, y).a, 0.1f, "투명해야 할 오른쪽이 불투명함");
            }
            finally
            {
                Object.DestroyImmediate(pixels);
            }
        });

        /// <summary>
        /// 1024x512 시험 영상의 정보, 탐색한 프레임, 재생 중에 보이는 그림이 맞는지 확인함.
        /// </summary>
        private async UniTask AssertLargeFramesAsync()
        {
            Assert.AreEqual(LargeWidth, _player.Info.Width);
            Assert.AreEqual(LargeHeight, _player.Info.Height);
            Assert.AreEqual(FrameCount, _player.Info.FrameCount);

            foreach (long target in new long[] { 37, 89, 5, 60 })
            {
                Assert.IsTrue(await _player.SeekToFrameAsync(target, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), $"{target} 탐색이 끝나지 않음");
                Assert.AreEqual(target, _player.CurrentFrame);
                Assert.AreEqual(target, ReadLargeFrameIndex(_player.Texture), $"{target} 탐색 뒤 보이는 그림이 다름");
            }

            // 60번에서 재생해 그림이 차례로 올라오는지(뒤로 가거나 다른 그림이 섞이지 않는지) 봄
            _player.Play();
            long previous = 60;
            float elapsed = 0f;
            int changes = 0;
            while (elapsed < 0.6f)
            {
                await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
                elapsed += Time.unscaledDeltaTime;
                long shown = ReadLargeFrameIndex(_player.Texture);
                Assert.GreaterOrEqual(shown, previous, "재생 중 그림이 뒤로 감");
                Assert.LessOrEqual(shown, FrameCount - 1);
                if (shown != previous) changes++;
                previous = shown;
            }

            _player.Pause();
            Assert.Greater(changes, 5, "재생 중 그림이 바뀌지 않음");
        }

        /// <summary>
        /// 1024x512 그림을 시험 영상 원래 크기(128x64)로 줄여 프레임 번호를 읽음.
        /// </summary>
        private static long ReadLargeFrameIndex(Texture texture)
        {
            Assert.IsTrue(texture, "텍스처가 없음");
            RenderTexture rt = RenderTexture.GetTemporary(VideoWidth, VideoHeight, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(texture, rt);
            Texture2D pixels = MediaPlayerTests.ReadPixels(rt);
            RenderTexture.ReleaseTemporary(rt);
            try
            {
                return MediaPlayerTests.DecodeFrameIndex(pixels);
            }
            finally
            {
                Object.DestroyImmediate(pixels);
            }
        }

        /// <summary>
        /// FFmpeg 백엔드로 시험 영상을 엶.
        /// </summary>
        private UniTask<bool> OpenAsync(string file, bool useHardware = false)
        {
            MediaOpenOptions options = new MediaOpenOptions { Backend = MediaBackendKind.Ffmpeg, Muted = true, HardwareDecoding = useHardware };
            string path = Path.Combine(MediaPlayerTests.GetMediaFolder(), file);
            return _player.OpenAsync(path, options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
        }
    }
}
