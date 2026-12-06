using System.Collections;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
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
        /// FFmpeg 백엔드로 시험 영상을 엶.
        /// </summary>
        private UniTask<bool> OpenAsync(string file)
        {
            MediaOpenOptions options = new MediaOpenOptions { Backend = MediaBackendKind.Ffmpeg, Muted = true };
            string path = Path.Combine(MediaPlayerTests.GetMediaFolder(), file);
            return _player.OpenAsync(path, options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
        }
    }
}
