using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using MessagePipe;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using VContainer;
using HuliacDev.App;
using HuliacDev.Data;
using HuliacDev.Utils;
using ZLogger;

namespace HuliacDev.Core
{
    /// <summary>
    /// 일정 시간 동안 입력이 없으면 InactivityTimeoutEvent를 발행하는 범용 비활동 타이머.
    /// "최초 화면"이 별도 씬인지, 같은 씬의 첫 패널인지는 프로젝트마다 다르므로,
    /// 이 컴포넌트는 언제 타임아웃됐는지만 알리고 실제 복귀 로직은 프로젝트가
    /// ISubscriber&lt;InactivityTimeoutEvent&gt;를 구독해 구현함.
    /// 타이틀 같은 대기화면이 보이는 동안에는 되돌아갈 곳이 없으므로 시간을 재지 않음. 대기화면은 프로젝트가
    /// <see cref="IdleScreen"/> 컴포넌트나 <see cref="SetOnIdleScreen"/>으로 알려야 하며, 알리지 않은 채 타임아웃되면 경고를 한 번 남김.
    /// Settings.json의 useInactivityTimer가 false거나 resetTime이 0 이하이면 동작하지 않음.
    /// 긴 영상 재생처럼 입력 없이도 사용자가 실제로는 콘텐츠를 보고 있는 구간에서는
    /// Pause()/Resume()으로 카운트를 일시 중지할 수 있음.
    /// 조이스틱처럼 손대지 않아도 상태를 주기적으로 보내는 장치가 있으므로, 값이 실제로 바뀐 입력만 활동으로 봄.
    /// </summary>
    public class InactivityTimer : MonoBehaviour
    {
        /// <summary>
        /// 축 값이 마지막으로 활동으로 본 값에서 이만큼 이상 움직여야 활동으로 봄. 축 범위(-1~1, 0~1)에 비해 작게 잡아
        /// 사람이 움직이면 바로 넘고, 손대지 않은 아날로그 축의 잡음은 넘지 않게 함.
        /// </summary>
        private const float AxisActivityThreshold = 0.1f;

        /// <summary>
        /// 축마다 마지막으로 활동으로 본 값. 보고마다 조금씩 움직이는 느린 조작도 누적해 잡으려고 직전 상태가 아니라 이 값과 비교함.
        /// </summary>
        private readonly Dictionary<InputControl, float> _axisBaselines = new Dictionary<InputControl, float>();

        private IPublisher<InactivityTimeoutEvent> _publisher;
        private ILogger<InactivityTimer> _logger;
        private AppSettingsProvider _settingsProvider;

        private float _timeoutSeconds;
        private float _lastActivityTime;

        private bool _isOriginal;
        private bool _isEnabled;
        private bool _isPaused;
        private bool _hasTimedOut;
        private bool _isIdleSetByCode;
        private bool _wasOnIdleScreen;
        private bool _shouldWarnNoIdleScreen = true;

        /// <summary>Settings.json 로드가 끝난 뒤 타이머가 활성화된 상태인지.</summary>
        public bool IsEnabled => _isEnabled;

        /// <summary>Pause() 호출로 카운트가 일시 중지된 상태인지.</summary>
        public bool IsPaused => _isPaused;

        /// <summary>대기화면이 보여 시간을 재지 않는 상태인지. Pause()와 따로 관리되므로 Resume()을 불러도 풀리지 않음.</summary>
        public bool IsOnIdleScreen => _isIdleSetByCode || IdleScreen.IsAnyVisible;

        /// <summary>
        /// VContainer 의존성 주입.
        /// 메시지 파이프 퍼블리셔, ZLogger 및 설정 제공자 할당.
        /// </summary>
        [Inject]
        public virtual void Construct(IPublisher<InactivityTimeoutEvent> publisher, ILogger<InactivityTimer> logger,
            AppSettingsProvider settingsProvider)
        {
            _publisher = publisher;
            _logger = logger;
            _settingsProvider = settingsProvider;
        }

        /// <summary>
        /// 씬 전환 후에도 비활동 상태를 계속 추적할 수 있도록 파괴를 방지함.
        /// 중복 생성 시 기존 인스턴스를 유지하고 새로 생성된 객체를 파괴함.
        /// </summary>
        protected virtual void Awake()
        {
            if (SingletonGuard<InactivityTimer>.CheckDuplicate(this, out _isOriginal))
            {
                return;
            }
        }

        /// <summary>
        /// 모든 입력 장치의 전역 이벤트와 장치 변경 알림 구독을 시작함.
        /// </summary>
        protected virtual void OnEnable()
        {
            if (!_isOriginal) return;

            InputSystem.onEvent += OnAnyInputEvent;
            InputSystem.onDeviceChange += OnDeviceChange;
        }

        /// <summary>
        /// 입력 이벤트 구독을 해제함.
        /// </summary>
        protected virtual void OnDisable()
        {
            InputSystem.onEvent -= OnAnyInputEvent;
            InputSystem.onDeviceChange -= OnDeviceChange;
            _axisBaselines.Clear();
        }

        /// <summary>
        /// 장치가 제거되거나 리셋되면 축 기준값을 모두 비움. 앱을 끄기 전까지 OnDisable이 불리지 않으므로, 제거 때 비우지 않으면
        /// 뽑은 장치의 컨트롤이 사전에 남아 장치를 붙잡음. 리셋(포커스를 잃을 때 등)은 onEvent 없이 상태만 기본값으로 바꾸므로,
        /// 비우지 않으면 누른 채 리셋된 키를 다시 누르는 순간을 기준값과 같아 놓침. 기준값은 다음 이벤트에서 그때 값으로 다시 잡힘.
        /// </summary>
        protected virtual void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change == InputDeviceChange.Removed || change == InputDeviceChange.SoftReset || change == InputDeviceChange.HardReset)
            {
                _axisBaselines.Clear();
            }
        }

        /// <summary>
        /// 의존성 주입을 검증하고 설정 로드를 시작함.
        /// </summary>
        protected virtual void Start()
        {
            if (!_isOriginal) return;
            // 주입 없이 컴포넌트만 붙인 경우 원인을 알기 어려운 NullReferenceException이 발생하므로
            // 무엇을 빠뜨렸는지 알려주고 중단함.
            if (_settingsProvider == null)
            {
                if (_logger != null)
                {
                    _logger.ZLogError($"[InactivityTimer] AppSettingsProvider was not injected. Check that RegisterComponentInHierarchy<InactivityTimer>() is registered on the LifetimeScope.");
                }
                else
                {
                    Debug.LogError("[InactivityTimer] Dependencies were not injected. Check that RegisterComponentInHierarchy<InactivityTimer>() is registered on the LifetimeScope.");
                }
                return;
            }

            LoadSettingsAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// Settings.json에서 useInactivityTimer/resetTime을 읽어와 타이머 동작 여부와 제한 시간을 결정함.
        /// </summary>
        protected virtual async UniTaskVoid LoadSettingsAsync(CancellationToken cancellationToken)
        {
            try
            {
                Settings settings = await _settingsProvider.GetAsync(cancellationToken);

                if (settings != null && settings.useInactivityTimer && settings.resetTime > 0f)
                {
                    _isEnabled = true;
                    // 앱을 켤 때 이미 보이던 대기화면은 설정을 읽기 전이라 로그를 남기지 못했으므로, 다음 Update에서 다시 남기게 함.
                    _wasOnIdleScreen = false;
                    _timeoutSeconds = settings.resetTime;

                    if (_logger != null)
                    {
                        _logger.ZLogInformation($"[InactivityTimer] Enabled. Will return to the first screen after {_timeoutSeconds}s of inactivity.");
                    }
                }
                else
                {
                    _isEnabled = false;

                    if (settings == null)
                    {
                        if (_logger != null) _logger.ZLogWarning($"[InactivityTimer] Settings could not be loaded. Timer disabled.");
                    }
                    else if (settings.useInactivityTimer && _logger != null)
                    {
                        _logger.ZLogWarning($"[InactivityTimer] useInactivityTimer is true but resetTime is not positive ({settings.resetTime}). Timer disabled.");
                    }
                    else if (_logger != null)
                    {
                        _logger.ZLogInformation($"[InactivityTimer] Disabled (useInactivityTimer is false).");
                    }
                }

                ResetTimer();
            }
            catch (OperationCanceledException)
            {
                // 오브젝트 파괴 시 정상적으로 취소됨
            }
        }

        /// <summary>
        /// 마지막 활동 이후 경과 시간을 검사해 타임아웃 시 이벤트를 1회 발행함.
        /// 대기화면이 보이는 동안은 매 프레임 카운트를 되돌려, 대기화면을 벗어난 때부터 전체 시간을 다시 잼.
        /// </summary>
        protected virtual void Update()
        {
            if (!_isOriginal) return;

            if (UpdateIdleScreenState())
            {
                ResetTimer();
                return;
            }

            if (!_isEnabled || _hasTimedOut || _isPaused)
            {
                return;
            }

            if (Time.unscaledTime - _lastActivityTime < _timeoutSeconds)
            {
                return;
            }

            _hasTimedOut = true;

            if (_logger != null)
            {
                _logger.ZLogInformation($"[InactivityTimer] No activity for {_timeoutSeconds}s. Publishing timeout event.");
            }

            if (_shouldWarnNoIdleScreen && _logger != null)
            {
                _shouldWarnNoIdleScreen = false;
                _logger.ZLogWarning($"[InactivityTimer] Timed out but no idle screen has been shown since the app started. Without one, the timeout event and the move_idle_timeout log are also sent on the title screen. Add the IdleScreen component to the title panel (or to any object in the title scene), or call SetOnIdleScreen(true/false).");
            }

            _publisher?.Publish(new InactivityTimeoutEvent());
        }

        /// <summary>
        /// 대기화면이 보이는지 확인하고, 바뀌었으면 카운트를 되돌리고 로그를 남김. 벗어난 프레임에도 되돌리므로,
        /// 대기화면 씬에서 다음 씬을 동기로 불러오느라 걸린 시간은 비활동 시간에 들어가지 않음. IdleScreen을 늘 켜져 있는 오브젝트에 붙여
        /// 타이머가 계속 멈춰 있는 경우를 로그로 알아볼 수 있게 함.
        /// </summary>
        /// <returns>대기화면이 보이는지.</returns>
        protected virtual bool UpdateIdleScreenState()
        {
            bool isOnIdleScreen = IsOnIdleScreen;
            if (isOnIdleScreen == _wasOnIdleScreen) return isOnIdleScreen;

            _wasOnIdleScreen = isOnIdleScreen;
            ResetTimer();
            if (isOnIdleScreen) _shouldWarnNoIdleScreen = false;

            if (_isEnabled && _logger != null)
            {
                if (isOnIdleScreen) _logger.ZLogInformation($"[InactivityTimer] Idle screen shown. Timer is on hold.");
                else _logger.ZLogInformation($"[InactivityTimer] Idle screen hidden.");
            }

            return isOnIdleScreen;
        }

        /// <summary>
        /// 마우스/터치/키보드/조이스틱 등 모든 입력 장치의 이벤트 가운데 값이 실제로 바뀐 것을 활동으로 취급함.
        /// UI 레이캐스트 대상 여부와 무관하게 화면 어디를 눌러도 감지되도록 Input System의
        /// 전역 이벤트를 사용함(특정 UI 위에 전체 화면 캐처를 깔면 다른 UI의 입력을 가로채는
        /// 부작용이 생기므로 피함).
        /// </summary>
        protected virtual void OnAnyInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (!HasActivity(eventPtr, device)) return;

            ResetTimer();
        }

        /// <summary>
        /// 상태 이벤트에 사람이 조작한 변화가 있는지 판단함.
        /// <para>
        /// Input System은 값이 바뀌었는지 보지 않고 장치가 보낸 보고마다 onEvent를 부르므로, 조이스틱처럼 손대지 않아도
        /// 상태를 주기적으로 보내는 장치를 꽂아 두면 보고마다 타이머가 초기화되어 시간 초과가 나지 않았음. 그래서 지금 상태와
        /// 다른 컨트롤만 보고(잡음으로 표시된 컨트롤은 제외됨), 축은 마지막으로 활동으로 본 값에서 문턱 이상 움직였을 때만
        /// 활동으로 봄. 장치 연결·해제 같은 상태 이벤트가 아닌 이벤트는 활동이 아님.
        /// </para>
        /// <para>
        /// 마우스·펜·터치스크린(Pointer)은 예전처럼 모든 상태 이벤트를 활동으로 봄. 손대지 않으면 보고를 보내지 않고,
        /// 터치스크린은 터치 하나씩(TouchState) 보내 장치 상태와 형식이 달라 바뀐 컨트롤을 세면 새 터치를 찾지 못하며,
        /// 마우스는 휠·이동량을 이벤트 없이 프레임마다 0으로 되돌려 같은 방향으로 계속 굴리는 휠을 기준값 비교로는 놓침.
        /// PlayStation·Switch 게임패드도 상태를 직접 해석하는 장치지만 onEvent 전에 이벤트를 장치 형식으로 바꿔 두므로 판정을 거침.
        /// </para>
        /// </summary>
        protected virtual bool HasActivity(InputEventPtr eventPtr, InputDevice device)
        {
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) return false;
            if (device is Pointer) return true;

            bool hasActivity = false;
            foreach (InputControl control in eventPtr.EnumerateChangedControls(device))
            {
                if (control is AxisControl axis)
                {
                    if (HasAxisMoved(axis, eventPtr)) hasActivity = true;
                }
                else
                {
                    hasActivity = true;
                }
            }

            return hasActivity;
        }

        /// <summary>
        /// 축 값이 마지막으로 활동으로 본 값에서 문턱 이상 움직였는지 판단하고, 움직였으면 그 값을 새 기준으로 삼음.
        /// 처음 보는 축은 이벤트를 받기 전의 현재 값을 기준으로 삼음. 버튼·키도 축(0·1)이라 누르고 뗄 때마다 문턱을 넘음.
        /// </summary>
        protected virtual bool HasAxisMoved(AxisControl axis, InputEventPtr eventPtr)
        {
            if (!axis.ReadValueFromEvent(eventPtr, out float value)) return false;

            if (!_axisBaselines.TryGetValue(axis, out float baseline))
            {
                baseline = axis.ReadValue();
                _axisBaselines[axis] = baseline;
            }

            if (Mathf.Abs(value - baseline) < AxisActivityThreshold) return false;

            _axisBaselines[axis] = value;
            return true;
        }

        /// <summary>
        /// 타이머의 카운트를 0부터 다시 시작함.
        /// </summary>
        public virtual void ResetTimer()
        {
            _lastActivityTime = Time.unscaledTime;
            _hasTimedOut = false;
        }

        /// <summary>
        /// 지금 대기화면(타이틀)인지 코드로 알림. <see cref="IdleScreen"/> 컴포넌트를 붙이기 어려운 화면에서만 쓰고,
        /// 대기화면에 들어갈 때 true, 벗어날 때 false로 부름. 보이는 IdleScreen이 있으면 이 값과 상관없이 대기화면으로 봄.
        /// </summary>
        public virtual void SetOnIdleScreen(bool isOnIdleScreen)
        {
            _isIdleSetByCode = isOnIdleScreen;
        }

        /// <summary>
        /// 비활동 시간 측정을 일시 중지함.
        /// 긴 동영상 재생 등 사용자 입력 없이 화면을 봐야 하는 상황에서 호출함. 대기화면에는 <see cref="IdleScreen"/>을 씀.
        /// </summary>
        public virtual void Pause()
        {
            _isPaused = true;
        }

        /// <summary>
        /// 일시 중지를 해제함. 정지 중 흐른 실제 시간을 그대로 반영하면 재생이 끝나자마자
        /// 곧바로(또는 얼마 안 가) 타임아웃되므로, 재개 시점을 새 활동으로 취급해 ResetTimer로
        /// 카운트를 처음부터 다시 시작함.
        /// </summary>
        public virtual void Resume()
        {
            _isPaused = false;
            ResetTimer();
        }

        /// <summary>
        /// 원본 인스턴스일 때만 싱글톤 점유를 해제함.
        /// </summary>
        protected virtual void OnDestroy()
        {
            SingletonGuard<InactivityTimer>.Release(_isOriginal);
        }
    }
}
