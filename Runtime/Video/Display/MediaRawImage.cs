using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.UI;
using VContainer;
using ZLogger;

namespace HuliacDev.Video
{
    /// <summary>
    /// MediaPlayer의 텍스처를 같은 오브젝트의 RawImage에 보여 주는 컴포넌트. 위아래가 뒤집힌 텍스처는 uvRect로 바로잡음.
    /// <para>
    /// 영상이 없거나 아직 첫 그림이 없으면 Inspector의 defaultTexture를 보여 줌(없으면 RawImage를 끔).
    /// </para>
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public sealed class MediaRawImage : MonoBehaviour
    {
        private static readonly Rect NormalUv = new Rect(0f, 0f, 1f, 1f);
        private static readonly Rect FlippedUv = new Rect(0f, 1f, 1f, -1f);

        [SerializeField] private MediaPlayer player;
        [SerializeField] private Texture defaultTexture;

        private ILogger<MediaRawImage> _logger;
        private RawImage _rawImage;
        private Texture _appliedTexture;
        private bool _appliedFlip;
        private bool _hasApplied;

        /// <summary>
        /// VContainer 의존성 주입. 로거 할당.
        /// </summary>
        [Inject]
        public void Construct(ILogger<MediaRawImage> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// 보여 줄 재생기. 코드에서 바꿔도 됨.
        /// </summary>
        public MediaPlayer Player
        {
            get => player;
            set => player = value;
        }

        /// <summary>
        /// 영상이 없거나 아직 첫 그림이 없을 때 보여 줄 텍스처. null이면 그동안 RawImage를 끔(클릭도 받지 않음).
        /// </summary>
        public Texture DefaultTexture
        {
            get => defaultTexture;
            set => defaultTexture = value;
        }

        /// <summary>
        /// 같은 오브젝트의 RawImage를 찾아 둠.
        /// </summary>
        private void Awake()
        {
            if (!TryGetComponent(out _rawImage) && _logger != null)
            {
                _logger.ZLogError($"[MediaRawImage] RawImage is missing on {name}.");
            }
        }

        /// <summary>
        /// 재생기 텍스처가 바뀌었을 때만 RawImage에 넣음.
        /// </summary>
        private void LateUpdate()
        {
            if (!_rawImage) return;

            Texture texture = player ? player.Texture : null;
            bool flip = texture && player.TextureLayout.FlipY;
            if (!texture) texture = defaultTexture;

            // 파괴된 텍스처는 Unity의 == 에서 null과 같게 보이므로 참조로 비교함.
            if (_hasApplied && ReferenceEquals(texture, _appliedTexture) && flip == _appliedFlip) return;

            _hasApplied = true;
            _appliedTexture = texture;
            _appliedFlip = flip;
            _rawImage.texture = texture;
            _rawImage.uvRect = flip ? FlippedUv : NormalUv;
            _rawImage.enabled = texture;
        }
    }
}
