using System;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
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
    /// RootLifetimeScope.ConfigureInputLog가 엔트리포인트로 등록하며 항상 켜져 있음. 남기지 않으려면 그 메서드를 빈 본문으로 override함.
    /// </para>
    /// </summary>
    public sealed class InputLogger : IStartable, IDisposable
    {
        private readonly ILogger<InputLogger> _logger;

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
        public void Start()
        {
            InputSystem.onEvent += OnInputEvent;
        }

        /// <summary>
        /// 입력 이벤트 구독을 해제함.
        /// </summary>
        public void Dispose()
        {
            InputSystem.onEvent -= OnInputEvent;
        }

        /// <summary>
        /// 대상 장치의 상태 이벤트에서 이번에 눌린 버튼을 찾아 로그를 남김.
        /// onEvent는 상태가 적용되기 전에 불리므로, 지금 눌려 있지 않고 이벤트 값으로는 눌린 버튼이 이번에 눌린 것임.
        /// 같은 상태를 주기적으로 보내는 장치의 보고는 바뀐 컨트롤이 없어 남지 않음.
        /// </summary>
        private void OnInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (!IsLoggedDevice(device)) return;
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) return;

            foreach (InputControl control in eventPtr.EnumerateChangedControls(device))
            {
                if (control is ButtonControl button && !button.isPressed
                    && button.ReadValueFromEvent(eventPtr, out float value) && button.IsValueConsideredPressed(value))
                {
                    _logger.ZLogInformation($"[InputLogger] Pressed {control.path}");
                }
            }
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
