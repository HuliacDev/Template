using Microsoft.Extensions.Logging;
using UnityEngine;
using VContainer;
using ZLogger;

namespace HuliacDev.Video
{
    /// <summary>
    /// MediaPlayer의 텍스처를 RGBA RenderTexture로 옮기는 컴포넌트. 새 그림이 올라올 때(Unity VideoPlayer 백엔드는 그 뒤 0.2초까지)만 복사하고, 위아래 뒤집힘을 바로잡음.
    /// <para>
    /// targetTexture를 Inspector에서 연결하면 그 텍스처에 그리고, 비워 두면 영상 크기로 만들어 Output으로 내보냄(직접 만든 것만 파괴함).
    /// RenderTexture를 받는 다른 시스템(머티리얼, UI, 후처리)에 영상을 넘길 때 씀.
    /// </para>
    /// </summary>
    public sealed class MediaToRenderTexture : MonoBehaviour
    {
        [SerializeField] private MediaPlayer player;
        [SerializeField] private RenderTexture targetTexture;

        // Unity VideoPlayer 백엔드에서 새 그림 알림 뒤 몇 초 더 복사할지. 이 백엔드는 부하가 크면 텍스처 내용이 알림보다 늦게 바뀜.
        // 프레임 횟수로 세면 화면 주사율이 높을 때 너무 빨리 끝나므로 시간으로 셈.
        private const float ExtraCopySeconds = 0.2f;

        private ILogger<MediaToRenderTexture> _logger;
        private RenderTexture _ownedTexture;
        // 새 그림 뒤 더 복사할 남은 시간(초)
        private float _extraCopySeconds;
        private int _copiedUpdateCount = -1;

        /// <summary>
        /// VContainer 의존성 주입. 로거 할당.
        /// </summary>
        [Inject]
        public void Construct(ILogger<MediaToRenderTexture> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// 보여 줄 재생기. 코드에서 바꿔도 됨.
        /// </summary>
        public MediaPlayer Player
        {
            get => player;
            set
            {
                player = value;
                _copiedUpdateCount = -1;
            }
        }

        /// <summary>
        /// 영상이 그려지는 RenderTexture. 첫 그림을 복사하기 전에는 연결한 targetTexture(없으면 null).
        /// targetTexture를 비워 두면 영상 크기가 바뀔 때 새 RenderTexture로 바뀌므로, 다른 곳에 넘길 때는 그때마다 다시 읽을 것.
        /// </summary>
        public RenderTexture Output => targetTexture ? targetTexture : _ownedTexture;

        /// <summary>
        /// 새 그림이 올라왔으면 RenderTexture로 복사함. Unity VideoPlayer 백엔드면 늦게 바뀐 내용을 받으려고 그 뒤 0.2초 동안 더 복사함.
        /// </summary>
        private void LateUpdate()
        {
            if (!player) return;

            Texture source = player.Texture;
            if (!source) return;

            int updateCount = player.TextureUpdateCount;
            if (updateCount != _copiedUpdateCount)
            {
                // FFmpeg 백엔드는 알림과 같은 프레임에 내용이 정해지므로 더 복사하지 않음.
                _extraCopySeconds = player.ActiveBackend == MediaBackendKind.UnityVideo ? ExtraCopySeconds : 0f;
            }
            else if (_extraCopySeconds > 0f)
            {
                _extraCopySeconds -= Time.unscaledDeltaTime;
            }
            else
            {
                return;
            }

            RenderTexture destination = GetDestination(source.width, source.height);
            if (!destination) return;

            _copiedUpdateCount = updateCount;
            if (player.TextureLayout.FlipY)
            {
                Graphics.Blit(source, destination, new Vector2(1f, -1f), new Vector2(0f, 1f));
            }
            else
            {
                Graphics.Blit(source, destination);
            }
        }

        /// <summary>
        /// 직접 만든 RenderTexture를 해제함.
        /// </summary>
        private void OnDestroy()
        {
            ReleaseOwnedTexture();
        }

        /// <summary>
        /// 그릴 RenderTexture를 돌려줌. 연결한 것이 없으면 영상 크기로 만들고, 크기가 바뀌면 다시 만듦.
        /// </summary>
        private RenderTexture GetDestination(int width, int height)
        {
            if (targetTexture) return targetTexture;

            if (_ownedTexture && _ownedTexture.width == width && _ownedTexture.height == height) return _ownedTexture;

            ReleaseOwnedTexture();
            if (width <= 0 || height <= 0)
            {
                if (_logger != null) _logger.ZLogWarning($"[MediaToRenderTexture] Invalid movie size {width}x{height} on {name}.");
                return null;
            }

            // 영상 복사만 하고 깊이 테스트가 없으므로 깊이 버퍼 없이 만듦.
            _ownedTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            _ownedTexture.name = "MediaToRenderTexture";
            _ownedTexture.Create();
            return _ownedTexture;
        }

        /// <summary>
        /// 직접 만든 RenderTexture가 있으면 해제·파괴함.
        /// </summary>
        private void ReleaseOwnedTexture()
        {
            if (!_ownedTexture) return;

            _ownedTexture.Release();
            Destroy(_ownedTexture);
            _ownedTexture = null;
        }
    }
}
