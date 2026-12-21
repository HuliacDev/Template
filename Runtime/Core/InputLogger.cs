using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.InputSystem.LowLevel;
using VContainer.Unity;
using ZLogger;

namespace HuliacDev.Core
{
    /// <summary>
    /// 키보드 키·마우스 버튼·조이스틱(게임패드 포함) 버튼을 누를 때마다 어느 장치의 어느 버튼인지 로그에 한 줄씩 남기는 서비스.
    /// <para>
    /// 현장에서 버튼이 안 먹는다거나 무입력 복귀가 이상할 때, 앱에 입력이 실제로 들어왔는지 로그 파일만 보고 알 수 있게 함.
    /// 누를 때만 남기고 뗄 때·마우스 이동·스틱과 축 움직임·터치는 남기지 않음. 로그 형식은
    /// "[InputLogger] Pressed /Keyboard/space" 처럼 Input System의 컨트롤 경로를 씀(경로 앞부분이 장치 이름이라 조이스틱이 여러 대여도 구분됨).
    /// 게임패드 트리거는 버튼 컨트롤이라 눌림 기준을 넘으면 남김.
    /// </para>
    /// <para>
    /// 무엇을 하려고 누른 것인지 알 수 있게, 그 버튼에 묶인 켜진 입력 액션("(action: Debug/ToggleInspector)")과
    /// 마우스로 누른 자리의 맨 위 uGUI 오브젝트("(UI: 장면/Canvas/StartButton)")를 같은 줄 끝에 붙임. 해당하는 것이 없으면 붙이지 않음.
    /// 눌러서 실제로 바뀐 것은 그 기능 쪽이 따로 남김(예: GameManagerBase의 로그 뷰어·인스펙터 열고 닫기, RuntimeInspectorPanel의 고르기·값 바꾸기).
    /// </para>
    /// <para>
    /// RootLifetimeScope.ConfigureInputLog가 엔트리포인트로 등록하며 항상 켜져 있음. 남기지 않으려면 그 메서드를 빈 본문으로 override함.
    /// </para>
    /// </summary>
    public class InputLogger : IStartable, IDisposable
    {
        private readonly ILogger<InputLogger> _logger;
        private readonly List<InputAction> _enabledActions = new List<InputAction>();
        private readonly List<RaycastResult> _raycastResults = new List<RaycastResult>();
        private readonly StringBuilder _detail = new StringBuilder(128);
        private PointerEventData _pointerData;
        private EventSystem _pointerDataOwner;

        /// <summary>
        /// 로그를 남길 로거를 주입받음.
        /// </summary>
        public InputLogger(ILogger<InputLogger> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// 모든 입력 장치의 이벤트 구독을 시작함.
        /// </summary>
        public virtual void Start()
        {
            InputSystem.onEvent += OnInputEvent;
        }

        /// <summary>
        /// 입력 이벤트 구독을 해제함.
        /// </summary>
        public virtual void Dispose()
        {
            InputSystem.onEvent -= OnInputEvent;
        }

        /// <summary>
        /// 대상 장치의 상태 이벤트에서 이번에 눌린 버튼을 찾아 로그를 남김.
        /// onEvent는 상태가 적용되기 전에 불리므로, 지금 눌려 있지 않고 이벤트 값으로는 눌린 버튼이 이번에 눌린 것임.
        /// 같은 상태를 주기적으로 보내는 장치의 보고는 바뀐 컨트롤이 없어 남지 않음.
        /// </summary>
        protected virtual void OnInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (!IsLoggedDevice(device)) return;
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) return;

            foreach (InputControl control in eventPtr.EnumerateChangedControls(device))
            {
                if (control is ButtonControl button && !button.isPressed
                    && button.ReadValueFromEvent(eventPtr, out float value) && button.IsValueConsideredPressed(value))
                {
                    string detail = DescribeTarget(control, device, eventPtr);
                    _logger.ZLogInformation($"[InputLogger] Pressed {control.path}{detail}");
                }
            }
        }

        /// <summary>
        /// 눌린 버튼에 묶인 켜진 입력 액션과, 마우스면 누른 자리의 맨 위 uGUI 오브젝트를 " (action: …) (UI: …)" 형태로 만듦. 없으면 빈 문자열.
        /// 누를 때만 불리므로 그때의 문자열 할당은 허용함. 목록·이벤트 데이터는 다시 씀.
        /// 장면의 레이캐스터가 예외를 던져도 기본 "Pressed" 줄은 남도록 덧붙일 내용만 버림.
        /// </summary>
        protected virtual string DescribeTarget(InputControl control, InputDevice device, InputEventPtr eventPtr)
        {
            _detail.Clear();
            try
            {
                AppendActions(control);
                if (device is Mouse mouse) AppendUiTarget(mouse, eventPtr);
            }
            catch (Exception)
            {
                _detail.Clear();
            }
            finally
            {
                // 다음 입력까지 액션·결과 참조를 붙들지 않게 비움.
                _enabledActions.Clear();
                _raycastResults.Clear();
            }

            return _detail.Length == 0 ? string.Empty : _detail.ToString();
        }

        /// <summary>이 컨트롤에 묶인 지금 켜진 입력 액션 이름(맵/액션)을 붙임.</summary>
        protected virtual void AppendActions(InputControl control)
        {
            _enabledActions.Clear();
            InputSystem.ListEnabledActions(_enabledActions);
            bool first = true;
            for (int i = 0; i < _enabledActions.Count; i++)
            {
                InputAction action = _enabledActions[i];
                ReadOnlyArray<InputControl> controls = action.controls;
                for (int c = 0; c < controls.Count; c++)
                {
                    if (controls[c] != control) continue;

                    _detail.Append(first ? " (action: " : ", ");
                    if (action.actionMap != null && !string.IsNullOrEmpty(action.actionMap.name)) _detail.Append(action.actionMap.name).Append('/');
                    _detail.Append(action.name);
                    first = false;
                    break;
                }
            }

            if (!first) _detail.Append(')');
        }

        /// <summary>
        /// 마우스 자리에서 EventSystem 레이캐스트로 맨 위 오브젝트를 찾아 그 장면 경로를 붙임. 보통 uGUI이고, 장면에 Physics Raycaster가 있으면
        /// 3D·2D 오브젝트도 잡힘. 클릭과 위치가 한 이벤트에 함께 오면(원격 제어, 프레임이 밀린 때) 아직 적용되지 않은 이벤트의 위치를 씀.
        /// </summary>
        protected virtual void AppendUiTarget(Mouse mouse, InputEventPtr eventPtr)
        {
            EventSystem eventSystem = EventSystem.current;
            if (!eventSystem) return;

            if (_pointerData == null || _pointerDataOwner != eventSystem)
            {
                _pointerData = new PointerEventData(eventSystem);
                _pointerDataOwner = eventSystem;
            }

            _pointerData.position = mouse.position.ReadValueFromEvent(eventPtr, out Vector2 eventPosition) ? eventPosition : mouse.position.ReadValue();
            _raycastResults.Clear();
            eventSystem.RaycastAll(_pointerData, _raycastResults);
            if (_raycastResults.Count == 0) return;

            GameObject target = _raycastResults[0].gameObject;
            if (!target) return;

            _detail.Append(" (UI: ").Append(target.scene.name).Append('/');
            AppendPath(target.transform);
            _detail.Append(')');
        }

        protected virtual void AppendPath(Transform target)
        {
            if (target.parent)
            {
                AppendPath(target.parent);
                _detail.Append('/');
            }

            _detail.Append(target.name);
        }

        /// <summary>
        /// 버튼 입력을 남길 장치인지 판단함. 키보드·마우스·조이스틱·게임패드만 남기고 터치스크린·펜은 남기지 않음.
        /// </summary>
        private static bool IsLoggedDevice(InputDevice device)
        {
            return device is Keyboard || device is Mouse || device is Joystick || device is Gamepad;
        }
    }
}
