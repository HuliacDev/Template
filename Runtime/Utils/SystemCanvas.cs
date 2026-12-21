using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI; // GraphicRaycaster 사용을 위해 추가
using VContainer;
using HuliacDev.UI;
using ZLogger;

namespace HuliacDev.Utils
{
    public class SystemCanvas : MonoBehaviour
    {
        private ILogger<SystemCanvas> _logger;
        private ILogger<OptionsPanel> _optionsLogger;
        private TemplateInputActions _inputActions;
        private OptionsPanel _options;

        // 중복 생성되어 파괴되는 객체가 정적 플래그를 건드리는 것을 막기 위한 인스턴스 확인 변수
        private bool _isOriginal;

        /// <summary>
        /// 운영자가 ToggleOptions 키(기본 O)로 여는 옵션 패널. 처음 읽거나 키를 누를 때 이 캔버스 아래에 만듦.
        /// 프로젝트는 GameManagerBase.ConfigureOptions에서 받아 탭이나 항목을 더함.
        /// </summary>
        public OptionsPanel Options
        {
            get
            {
                if (!_options)
                {
                    _options = OptionsPanel.Create(transform, _optionsLogger);
                }

                return _options;
            }
        }

        /// <summary>
        /// VContainer 의존성 주입.
        /// ZLogger 할당과 옵션 패널 토글 키(System/ToggleOptions) 연결. 입력 액션은 선택적 의존성이라
        /// ResolveOrDefault로 조회하며, 없으면 키 없이 Options로만 패널을 쓸 수 있음.
        /// </summary>
        [Inject]
        public virtual void Construct(ILogger<SystemCanvas> logger, IObjectResolver resolver)
        {
            _logger = logger;
            _optionsLogger = resolver.ResolveOrDefault<ILogger<OptionsPanel>>();
            _inputActions = resolver.ResolveOrDefault<TemplateInputActions>();

            if (_inputActions != null)
            {
                _inputActions.System.ToggleOptions.performed += OnToggleOptions;
                _inputActions.System.ToggleOptions.Enable();
            }
            else if (_logger != null)
            {
                _logger.ZLogWarning($"[SystemCanvas] TemplateInputActions is not registered, so the ToggleOptions key is unavailable.");
            }
        }

        /// <summary>
        /// 중복 생성을 방지하고 캔버스를 초기화함.
        /// </summary>
        protected virtual void Awake()
        {
            if (SingletonGuard<SystemCanvas>.CheckDuplicate(this, out _isOriginal))
            {
                return;
            }

            InitializeCanvas();
        }

        /// <summary>
        /// 원본 객체가 파괴될 때만 정적 플래그를 해제하여 다음 번 생성이 가능하게 함.
        /// </summary>
        protected virtual void OnDestroy()
        {
            SingletonGuard<SystemCanvas>.Release(_isOriginal);

            if (_inputActions != null)
            {
                _inputActions.System.ToggleOptions.performed -= OnToggleOptions;
                _inputActions = null;
            }
        }

        /// <summary>
        /// 옵션 패널 토글 키를 누르면 패널을 열거나 닫음. 곧 파괴될 중복 인스턴스는 패널을 만들지 않음.
        /// 패널이나 화면의 다른 글자 입력 칸에 적는 중이면 무시해, 적는 글자(기본 O)로 패널이 열리거나 닫히지 않게 함.
        /// </summary>
        protected virtual void OnToggleOptions(InputAction.CallbackContext _)
        {
            if (!_isOriginal) return;
            if ((_options && _options.IsEditingText) || TextInputFocus.IsTyping) return;

            Options.Toggle();
        }

        /// <summary>
        /// 캔버스의 렌더 모드와 Sorting Order를 설정하여 최상단 렌더링을 보장함.
        /// </summary>
        protected virtual void InitializeCanvas()
        {
            if (!TryGetComponent(out Canvas canvas))
            {
                canvas = gameObject.AddComponent<Canvas>();

                // 이 메서드는 Awake에서 호출되는데, VContainer 주입 시점과의 순서가 보장되지 않아
                // _logger가 아직 null일 수 있음. 그 경우 경고가 통째로 사라져 원인 파악이 어려우므로
                // Debug로 대체 출력함.
                if (_logger != null)
                {
                    _logger.ZLogWarning($"[SystemCanvas] Canvas component missing. Added default at runtime.");
                }
                else
                {
                    Debug.LogWarning("[SystemCanvas] Canvas component missing. Added default at runtime.");
                }
            }
    
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; 
            canvas.sortingOrder = 30000; 
            
            if (!TryGetComponent(out GraphicRaycaster raycaster))
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }
        }
    }
}