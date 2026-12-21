using System;
using Cysharp.Threading.Tasks;
using MessagePipe;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using VContainer;
using VContainer.Unity;
using HuliacDev.App;
using HuliacDev.Data;
using HuliacDev.Debugging;
using HuliacDev.UI;
using HuliacDev.Utils;
using ZLogger;

namespace HuliacDev.Core
{
    /// <summary> 게임 매니저 베이스 클래스. </summary>
    public abstract class GameManagerBase : MonoBehaviour
    {
        // 커서 토글 표시 문구. 보임·숨김을 한눈에 구분하도록 상태 단어에 IMGUI 리치 텍스트 색을 입힘(로그에는 넣지 않음).
        // 상수로 두어 키를 누를 때 문자열을 새로 만들지 않음.
        private const string CursorShownMessage = "Mouse cursor <color=#5BD75B>SHOWN</color>";
        private const string CursorHiddenMessage = "Mouse cursor <color=#FF5A5A>HIDDEN</color>";

        // 예전 Reporter를 가리키던 칸. 같은 GUID를 이어받은 LogViewer를 그대로 가리킴.
        [FormerlySerializedAs("reporter")]
        [SerializeField] private LogViewer logViewer;
        [SerializeField] private GameObject inspectorContainer;
        
        protected Settings settings;
        
        private IPublisher<InspectorEvent> _publisher;
        private ILogger<GameManagerBase> _logger;
        private AppSettingsProvider _settingsProvider;
        private SystemCanvas _systemCanvas;
        private RootLifetimeScope _rootScope;

        private TemplateInputActions _inputActions;
        private StatusMessageOverlay _cursorStatusOverlay;
        private bool _ownsInputActions;
        private bool _hasRootScope;

        // 중복 생성되어 파괴되는 객체가 정적 플래그를 건드리는 것을 막기 위한 인스턴스 확인 변수
        private bool _isOriginal;

        /// <summary>
        /// 이 인스턴스가 살아남는 원본인지. base.Awake() 뒤에 false면 곧 파괴될 중복 인스턴스이므로 파생 클래스는 초기화를 건너뜀.
        /// </summary>
        protected bool IsOriginal => _isOriginal;

        /// <summary>
        /// 의존성 주입 및 Input Action 초기화.
        /// </summary>
        [Inject]
        public virtual void Construct(IPublisher<InspectorEvent> publisher, ILogger<GameManagerBase> logger,
            AppSettingsProvider settingsProvider, IObjectResolver resolver)
        {
            _publisher = publisher;
            _logger = logger;
            _settingsProvider = settingsProvider;

            // 선택적 의존성은 ResolveOrDefault로 조회한다. 매개변수 기본값(= null)은 이 VContainer
            // 버전이 주입 시 참조하지 않아, 미등록 시 null이 들어오는 대신 해석 예외가 난다.
            TemplateInputActions injectedInputActions = resolver.ResolveOrDefault<TemplateInputActions>();
            _systemCanvas = resolver.ResolveOrDefault<SystemCanvas>();
            _rootScope = FindRootScope(resolver.ResolveOrDefault<LifetimeScope>());
            _hasRootScope = _rootScope;

            // 주입받은 인스턴스가 있으면 사용하고 없으면 자체 생성 (소유권 플래그로 OnDestroy 시 Dispose 결정)
            _ownsInputActions = injectedInputActions == null;
            _inputActions = injectedInputActions ?? new TemplateInputActions();
            
            _inputActions.System.ToggleDebug.performed += OnToggleDebug;
            _inputActions.System.ToggleInspector.performed += OnToggleInspector;
            _inputActions.System.ToggleMouse.performed += OnToggleMouse;
            
            if (isActiveAndEnabled)
            {
                _inputActions.Enable();
            }
        }

        /// <summary>
        /// 씬 전환 시 매니저의 파괴를 방지함.
        /// 중복 생성 시 기존 객체를 보존하고 새로 생성된 객체를 파괴함.
        /// </summary>
        protected virtual void Awake()
        {
            if (SingletonGuard<GameManagerBase>.CheckDuplicate(this, out _isOriginal))
            {
                return;
            }
        }

        /// <summary>
        /// 입력 액션을 활성화하고 씬 로드 콜백을 연결함.
        /// </summary>
        protected virtual void OnEnable()
        {
            _inputActions?.Enable();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        /// <summary>
        /// 입력 액션을 비활성화하고 씬 로드 콜백을 해제함.
        /// </summary>
        protected virtual void OnDisable()
        {
            _inputActions?.Disable();
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }
        
        /// <summary>
        /// 원본 객체가 파괴될 때만 정적 플래그를 해제하여 다음 번 생성이 가능하게 함.
        /// (Domain Reload 비활성화 시 정적 필드가 유지되어 재생 2회차부터 자기 자신을 파괴하는 문제 방지)
        /// </summary>
        protected virtual void OnDestroy()
        {
            SingletonGuard<GameManagerBase>.Release(_isOriginal);

            if (_inputActions != null)
            {
                _inputActions.System.ToggleDebug.performed -= OnToggleDebug;
                _inputActions.System.ToggleInspector.performed -= OnToggleInspector;
                _inputActions.System.ToggleMouse.performed -= OnToggleMouse;

                if (_ownsInputActions)
                {
                    _inputActions.Dispose();
                }
                _inputActions = null;
            }

            // 오버레이는 씬을 넘어 유지되도록 만들었으므로, 매니저가 사라질 때 함께 파괴해야 남지 않음.
            if (_cursorStatusOverlay)
            {
                Destroy(_cursorStatusOverlay.gameObject);
                _cursorStatusOverlay = null;
            }
        }

        /// <summary>
        /// 디버그 토글 입력을 로그 뷰어 토글로 전달함. 글자 입력 칸에 적는 중이면 그 글자로 보고 무시함.
        /// </summary>
        protected virtual void OnToggleDebug(UnityEngine.InputSystem.InputAction.CallbackContext _)
        {
            if (TextInputFocus.IsTyping) return;
            ToggleLogViewer();
        }

        /// <summary>
        /// 인스펙터 토글 입력을 런타임 인스펙터 UI 토글로 전달함. 글자 입력 칸에 적는 중이면 그 글자로 보고 무시함.
        /// </summary>
        protected virtual void OnToggleInspector(UnityEngine.InputSystem.InputAction.CallbackContext _)
        {
            if (TextInputFocus.IsTyping) return;
            ToggleInspectorUI();
        }

        /// <summary>
        /// 마우스 토글 입력을 커서 표시 토글로 전달함. 글자 입력 칸에 적는 중이면 그 글자로 보고 무시함.
        /// </summary>
        protected virtual void OnToggleMouse(UnityEngine.InputSystem.InputAction.CallbackContext _)
        {
            if (TextInputFocus.IsTyping) return;
            ToggleCursorVisibility();
        }

        /// <summary>
        /// 런타임 시작 시 디버그 UI 및 커서를 초기화하고 비동기로 설정을 로드함.
        /// </summary>
        protected virtual void Start()
        {
            Cursor.visible = false;

            if (logViewer)
            {
                logViewer.Hide();
            }
            else
            {
                if (_logger != null) _logger.ZLogWarning($"[GameManagerBase] logViewer is null. Debug UI will be disabled.");
            }

            if (inspectorContainer)
            {
                inspectorContainer.SetActive(false);
            }
            else
            {
                if (_logger != null) _logger.ZLogWarning($"[GameManagerBase] inspectorContainer is null.");
            }

            if (_systemCanvas)
            {
                ConfigureOptions(_systemCanvas.Options);
            }
            else
            {
                if (_logger != null) _logger.ZLogWarning($"[GameManagerBase] SystemCanvas is not registered, so project options are not added to the options panel.");
            }
            
            LoadSettingsAsync().Forget();
        }

        /// <summary>
        /// 옵션 패널(ToggleOptions 키, 기본 O)에 프로젝트 탭이나 항목을 더하는 가상 훅 메서드. Start에서 한 번 불림.
        /// options.AddTab으로 탭을 더하거나 options.SettingsTab에 항목을 더함. 항목의 setter가 값을 바로 적용·저장하며,
        /// Settings.json 저장 버튼에는 포함되지 않음. 기본 구현은 아무것도 더하지 않음.
        /// </summary>
        protected virtual void ConfigureOptions(OptionsPanel options)
        {
        }

        /// <summary>
        /// 환경 설정을 비동기로 로드하여 메인 스레드 블로킹을 방지함.
        /// </summary>
        protected virtual async UniTaskVoid LoadSettingsAsync()
        {
            // 주입 없이 컴포넌트만 붙인 경우 원인을 알기 어려운 NullReferenceException이 발생하므로
            // 무엇을 빠뜨렸는지 알려주고 중단함.
            if (_settingsProvider == null)
            {
                if (_logger != null)
                {
                    _logger.ZLogError($"[GameManagerBase] AppSettingsProvider was not injected. Check that RegisterComponentInHierarchy is registered on the LifetimeScope.");
                }
                else
                {
                    Debug.LogError("[GameManagerBase] Dependencies were not injected. Check that RegisterComponentInHierarchy is registered on the LifetimeScope.");
                }
                return;
            }

            try
            {
                settings = await _settingsProvider.GetAsync(this.GetCancellationTokenOnDestroy());

                if (settings == null)
                {
                    if (_logger != null) _logger.ZLogError($"[GameManagerBase] Settings file not found.");
                }
                else
                {
                    ApplyFrameRateSettings();
                    OnSettingsLoaded(settings);
                }
            }
            catch (OperationCanceledException)
            {
                // 오브젝트 파괴로 인한 정상적인 취소
            }
        }

        /// <summary>
        /// Settings.json 로드가 완료되었을 때 호출되는 가상 훅 메서드.
        /// 파생 클래스에서 로드된 설정을 바탕으로 추가 초기화를 수행할 때 재정의함.
        /// </summary>
        protected virtual void OnSettingsLoaded(Settings loadedSettings)
        {
        }

        /// <summary>
        /// Settings.json의 targetFrameRate를 적용함. 0 이하(미설정)면 vSyncCount를 1로 켜서
        /// 프레임을 고정하지 않고 디스플레이 주사율을 따름(품질 레벨의 vSyncCount가 0이면 프레임 제한이 전혀 없어지므로).
        /// vSyncCount가 켜져 있으면 Application.targetFrameRate가 무시되므로, 값이 설정된 경우에는
        /// vSyncCount를 0으로 끄고 targetFrameRate를 적용함. 이때는 화면 전체가 움직이는 장면에 찢어짐이 보일 수 있음.
        /// 프로젝트별로 다른 정책이 필요하면 override하여 재정의 가능.
        /// </summary>
        protected virtual void ApplyFrameRateSettings()
        {
            if (settings.targetFrameRate <= 0)
            {
                QualitySettings.vSyncCount = 1;

                if (_logger != null) _logger.ZLogInformation($"[GameManagerBase] targetFrameRate is not set. VSync on (follows the display refresh rate).");
                return;
            }

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = settings.targetFrameRate;

            if (_logger != null) _logger.ZLogInformation($"[GameManagerBase] targetFrameRate applied: {settings.targetFrameRate}. VSync off.");
        }

        /// <summary>
        /// 로그 뷰어를 열거나 닫음.
        /// </summary>
        protected virtual void ToggleLogViewer()
        {
            if (!logViewer)
            {
                if (_logger != null) _logger.ZLogWarning($"[GameManagerBase] logViewer is null. Cannot toggle it.");
                return;
            }

            logViewer.Toggle();
            if (_logger != null) _logger.ZLogInformation($"[GameManagerBase] Log viewer {(logViewer.IsVisible ? "opened" : "closed")} by the ToggleDebug key.");
        }
        
        /// <summary>
        /// 런타임 인스펙터 UI의 활성화 상태를 토글하고, 닫을 때 InspectorEvent를 발행함.
        /// </summary>
        protected virtual void ToggleInspectorUI()
        {
            if (!inspectorContainer)
            {
                if (_logger != null) _logger.ZLogWarning($"[GameManagerBase] inspectorContainer is null. Cannot toggle inspector.");
                return;
            }

            bool isActivating = !inspectorContainer.activeSelf;
            inspectorContainer.SetActive(isActivating);
            if (_logger != null) _logger.ZLogInformation($"[GameManagerBase] Runtime inspector {(isActivating ? "opened" : "closed")} by the ToggleInspector key.");

            if (!isActivating)
            {
                _publisher?.Publish(new InspectorEvent());
            }
        }
        
        /// <summary>
        /// 마우스 커서의 표시 여부를 토글하고, 바뀐 상태를 화면 위쪽에 잠깐 표시하며 로그에 남김.
        /// 원격 제어 프로그램으로 보면 커서가 실제 화면과 다르게 그려질 수 있어, 키를 누른 결과를 화면 글자로 확인하게 함.
        /// </summary>
        internal void ToggleCursorVisibility()
        {
            bool isVisible = !Cursor.visible;
            Cursor.visible = isVisible;

            if (!_cursorStatusOverlay)
            {
                _cursorStatusOverlay = StatusMessageOverlay.Create("CursorStatusOverlay");
            }

            if (isVisible)
            {
                _cursorStatusOverlay.Show(CursorShownMessage);
                if (_logger != null) _logger.ZLogInformation($"[GameManagerBase] Mouse cursor shown by the ToggleMouse key.");
            }
            else
            {
                _cursorStatusOverlay.Show(CursorHiddenMessage);
                if (_logger != null) _logger.ZLogInformation($"[GameManagerBase] Mouse cursor hidden by the ToggleMouse key.");
            }
        }

        /// <summary>
        /// 씬 로드가 완료될 때마다 루트 스코프가 앞 씬과 함께 사라졌는지 확인하고, 씬 이름과 로드 모드를 기록함.
        /// </summary>
        protected virtual void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // 스코프가 파괴됐으면 아래 로거도 정리된 것이므로, 로거를 쓰기 전에 먼저 확인함.
            ReportDestroyedRootScope();

            if (_logger != null) _logger.ZLogInformation($"[GameManagerBase] Scene loaded: {scene.name} (mode: {mode})");
        }

        /// <summary>
        /// 이 매니저가 쓰는 루트 스코프가 파괴됐으면 오류를 한 번 남김.
        /// 루트 스코프를 씬에 두면 씬이 바뀔 때 컨테이너와 함께 단축키·이벤트 브로커·로거가 정리되는데, 씬을 넘어 남는 매니저는 그것을
        /// 계속 들고 있어 단축키와 무입력 복귀가 아무 흔적 없이 멈춤. 원인과 고칠 곳을 알리기 위함임.
        /// 주입받은 로거도 함께 정리돼 파일에 남지 않을 수 있으므로 Debug로 출력함.
        /// </summary>
        internal void ReportDestroyedRootScope()
        {
            if (!_hasRootScope || _rootScope) return;

            _hasRootScope = false;
            Debug.LogError("[GameManagerBase] The RootLifetimeScope was destroyed by a scene change, so shortcut keys and events of the managers that survive scene changes no longer work. " +
                           "Make the scope a prefab with GameManager and SystemCanvas as its children and set it as Root Lifetime Scope in VContainerSettings (section 7 of docs/INSTALL.md in the Template package).");
        }

        /// <summary>
        /// 주입한 스코프에서 부모로 올라가며 루트 스코프(RootLifetimeScope)를 찾음. 없으면 null.
        /// 매니저를 씬 스코프가 주입해도 단축키·이벤트·로거는 루트 스코프의 것이므로, 씬 스코프가 아니라 루트 스코프의 수명을 봐야 함.
        /// </summary>
        private static RootLifetimeScope FindRootScope(LifetimeScope scope)
        {
            while (scope)
            {
                if (scope is RootLifetimeScope rootScope) return rootScope;

                scope = scope.Parent;
            }

            return null;
        }
    }
}