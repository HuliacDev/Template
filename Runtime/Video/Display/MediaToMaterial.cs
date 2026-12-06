using Microsoft.Extensions.Logging;
using UnityEngine;
using VContainer;
using ZLogger;

namespace HuliacDev.Video
{
    /// <summary>
    /// MediaPlayer의 텍스처를 Renderer 머티리얼의 텍스처 속성에 넣는 컴포넌트. MaterialPropertyBlock을 써서 머티리얼 에셋을 복제·수정하지 않음.
    /// <para>
    /// 위아래가 뒤집힌 텍스처는 같은 이름의 _ST(배율·오프셋) 속성으로 바로잡으므로, 셰이더가 TRANSFORM_TEX를 써야 함.
    /// 텍스처 속성 이름의 기본값은 URP Lit·Unlit의 _BaseMap. Built-in 셰이더는 _MainTex로 바꿀 것.
    /// </para>
    /// </summary>
    public sealed class MediaToMaterial : MonoBehaviour
    {
        private static readonly Vector4 NormalSt = new Vector4(1f, 1f, 0f, 0f);
        private static readonly Vector4 FlippedSt = new Vector4(1f, -1f, 0f, 1f);

        [SerializeField] private MediaPlayer player;
        [SerializeField] private Renderer targetRenderer;
        [SerializeField] private Texture defaultTexture;
        [SerializeField] private string texturePropertyName = "_BaseMap";
        [SerializeField] private int materialIndex;

        private ILogger<MediaToMaterial> _logger;
        private MaterialPropertyBlock _block;
        private Texture _appliedTexture;
        private int _textureId;
        private int _textureStId;
        private bool _appliedFlip;
        private bool _hasApplied;

        /// <summary>
        /// VContainer 의존성 주입. 로거 할당.
        /// </summary>
        [Inject]
        public void Construct(ILogger<MediaToMaterial> logger)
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
        /// 속성 ID와 PropertyBlock을 미리 만듦.
        /// </summary>
        private void Awake()
        {
            _block = new MaterialPropertyBlock();
            _textureId = Shader.PropertyToID(texturePropertyName);
            _textureStId = Shader.PropertyToID(Cysharp.Text.ZString.Concat(texturePropertyName, "_ST"));
            if (!targetRenderer && _logger != null)
            {
                _logger.ZLogWarning($"[MediaToMaterial] targetRenderer is not assigned on {name}. The movie will not be shown.");
            }
        }

        /// <summary>
        /// 재생기 텍스처가 바뀌었을 때만 PropertyBlock을 갱신함.
        /// </summary>
        private void LateUpdate()
        {
            if (!targetRenderer) return;

            Texture texture = player ? player.Texture : null;
            bool flip = texture && player.TextureLayout.FlipY;
            if (!texture) texture = defaultTexture;

            // 파괴된 텍스처는 Unity의 == 에서 null과 같게 보이므로 참조로 비교함.
            if (_hasApplied && ReferenceEquals(texture, _appliedTexture) && flip == _appliedFlip) return;

            _hasApplied = true;
            _appliedTexture = texture;
            _appliedFlip = flip;
            targetRenderer.GetPropertyBlock(_block, materialIndex);
            if (texture)
            {
                _block.SetTexture(_textureId, texture);
            }
            else
            {
                _block.Clear();
            }

            _block.SetVector(_textureStId, flip ? FlippedSt : NormalSt);
            targetRenderer.SetPropertyBlock(_block, materialIndex);
        }
    }
}
