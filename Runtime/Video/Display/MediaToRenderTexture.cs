using System;
using Microsoft.Extensions.Logging;
using R3;
using UnityEngine;
using VContainer;
using ZLogger;

namespace HuliacDev.Video
{
    /// <summary>
    /// MediaPlayer의 그림을 RGBA RenderTexture로 내보내는 컴포넌트. 새 그림이 올라올 때(Unity VideoPlayer 백엔드는 그 뒤 0.2초까지)만 복사하고, 위아래 뒤집힘을 바로잡음.
    /// <para>
    /// targetTexture를 Inspector에서 연결하면 그 텍스처에 그리고, 비워 두면 영상 크기로 만들어 Output으로 내보냄(직접 만든 것만 파괴함).
    /// 비워 두었고 재생기가 이미 바로 선 RenderTexture에 그리면(FFmpeg 백엔드) 복사하지 않고 그 텍스처를 그대로 내보내며, 영상을 닫을 때만 마지막 그림을 복사해 남김.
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
        // 그대로 내보내기 시작해 더 쓰지 않는 복사본. Output을 Update에서 읽는 쪽이 새 텍스처로 바꿀 때까지 한 프레임 더 둠
        private RenderTexture _retiredTexture;
        // 복사하지 않고 그대로 내보내는 재생기의 텍스처(재생기가 파괴함). 복사해 내보내면 null
        private RenderTexture _sharedTexture;
        // _sharedTexture를 가진 재생기의 알림 구독. 닫히기 직전에 마지막 그림을 남기려고 받음
        private IDisposable _sharedSubscription;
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
                // 앞 재생기의 텍스처를 계속 내보내지 않게 마지막 그림만 남김(같은 재생기를 다시 넣을 때는 그대로 둠).
                if (!ReferenceEquals(player, value)) KeepLastFrame();
                player = value;
                _copiedUpdateCount = -1;
            }
        }

        /// <summary>
        /// 영상이 그려지는 RenderTexture. 첫 그림을 복사하기 전에는 연결한 targetTexture(없으면 null).
        /// targetTexture를 비워 두면 영상을 열고 닫을 때 다른 RenderTexture로 바뀔 수 있으므로, 다른 곳에 넘길 때는 그때마다 다시 읽을 것.
        /// </summary>
        public RenderTexture Output
        {
            get
            {
                if (targetTexture) return targetTexture;

                return _sharedTexture ? _sharedTexture : _ownedTexture;
            }
        }

        /// <summary>
        /// 새 그림이 올라왔으면 RenderTexture로 복사함(그대로 내보낼 수 있으면 복사하지 않음). Unity VideoPlayer 백엔드면 늦게 바뀐 내용을 받으려고 그 뒤 0.2초 동안 더 복사함.
        /// </summary>
        private void LateUpdate()
        {
            if (!ReferenceEquals(_retiredTexture, null)) ReleaseTexture(ref _retiredTexture);
            if (!player) return;

            Texture source = player.Texture;
            if (!source) return;

            // FFmpeg 백엔드의 텍스처는 이 컴포넌트가 만들 것과 크기·형식이 같은 RenderTexture라 한 번 더 복사할 까닭이 없음.
            if (!targetTexture && player.ActiveBackend == MediaBackendKind.Ffmpeg && !player.TextureLayout.FlipY && source is RenderTexture frame)
            {
                Share(frame);
                return;
            }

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

            StopSharing();
        }

        /// <summary>
        /// 재생기의 텍스처를 그대로 내보내기 시작함. 복사해 두던 RenderTexture는 다음 LateUpdate에서 놓음.
        /// </summary>
        private void Share(RenderTexture frame)
        {
            if (ReferenceEquals(frame, _sharedTexture)) return;

            StopSharing();
            _sharedTexture = frame;
            _sharedSubscription = player.Events.Subscribe(this, static (mediaEvent, self) =>
            {
                if (mediaEvent.Type == MediaEventType.Closing) self.KeepLastFrame();
            });
            ReleaseTexture(ref _retiredTexture);
            _retiredTexture = _ownedTexture;
            _ownedTexture = null;
            _copiedUpdateCount = -1;
        }

        /// <summary>
        /// 그대로 내보내던 텍스처를 재생기가 파괴하기 직전에 마지막 그림을 직접 만든 RenderTexture로 옮김. 닫은 뒤에도 Output에 그 그림이 남음.
        /// </summary>
        private void KeepLastFrame()
        {
            if (_sharedTexture && !targetTexture)
            {
                // 곧 파괴될 텍스처나 복사본이 활성 렌더 타깃으로 남지 않게 되돌림.
                RenderTexture previousActive = RenderTexture.active;
                RenderTexture destination = GetDestination(_sharedTexture.width, _sharedTexture.height);
                if (destination) Graphics.Blit(_sharedTexture, destination);
                RenderTexture.active = previousActive;
            }

            StopSharing();
        }

        /// <summary>
        /// 재생기의 텍스처를 내보내지 않음. 텍스처는 재생기 것이라 파괴하지 않음.
        /// </summary>
        private void StopSharing()
        {
            if (_sharedSubscription != null) _sharedSubscription.Dispose();
            _sharedSubscription = null;
            _sharedTexture = null;
        }

        /// <summary>
        /// 구독을 끊고 직접 만든 RenderTexture를 해제함.
        /// </summary>
        private void OnDestroy()
        {
            StopSharing();
            ReleaseTexture(ref _retiredTexture);
            ReleaseTexture(ref _ownedTexture);
        }

        /// <summary>
        /// 그릴 RenderTexture를 돌려줌. 연결한 것이 없으면 영상 크기로 만들고, 크기가 바뀌면 다시 만듦.
        /// </summary>
        private RenderTexture GetDestination(int width, int height)
        {
            if (targetTexture) return targetTexture;

            if (_ownedTexture && _ownedTexture.width == width && _ownedTexture.height == height) return _ownedTexture;

            ReleaseTexture(ref _ownedTexture);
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
        private static void ReleaseTexture(ref RenderTexture texture)
        {
            if (texture)
            {
                texture.Release();
                Destroy(texture);
            }

            texture = null;
        }
    }
}
