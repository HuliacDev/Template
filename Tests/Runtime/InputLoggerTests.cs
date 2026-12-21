using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using HuliacDev.Core;

namespace HuliacDev.Tests
{
    /// <summary>
    /// InputLogger가 키보드 키·마우스 버튼·조이스틱 버튼을 누를 때만 한 줄씩 남기는지 검증함.
    /// 뗄 때, 같은 상태를 주기적으로 보내는 장치의 보고, 마우스 이동·스틱, 터치는 남기지 않아야 함.
    /// InputTestFixture로 실제 장치 입력을 막은 가상 입력 환경에서 실행하고, 남긴 문장은 받은 것을 모아 두는 로거로 확인함.
    /// </summary>
    public class InputLoggerTests : InputTestFixture
    {
        private RecordingLogger _logger;
        private InputLogger _inputLogger;

        /// <summary>
        /// 받은 로그 문장을 모아 두는 최소 ILogger 테스트 더블.
        /// </summary>
        private sealed class RecordingLogger : ILogger<InputLogger>
        {
            public readonly List<string> Messages = new List<string>();

            /// <summary>
            /// 로그 문장을 만들어 목록에 더함.
            /// </summary>
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                Messages.Add(formatter(state, exception));
            }

            /// <summary>
            /// 모든 수준을 남김.
            /// </summary>
            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            /// <summary>
            /// 범위는 쓰지 않음.
            /// </summary>
            public IDisposable BeginScope<TState>(TState state)
            {
                return null;
            }
        }

        /// <summary>
        /// 기반 클래스(InputTestFixture)의 Setup으로 가상 입력 환경이 준비된 뒤 InputLogger를 시작함.
        /// </summary>
        [SetUp]
        public void SetUpLogger()
        {
            _logger = new RecordingLogger();
            _inputLogger = new InputLogger(_logger);
            _inputLogger.Start();
        }

        /// <summary>
        /// 구독을 해제함. 실제 입력 환경 복원은 이후 기반 클래스의 TearDown이 담당함.
        /// </summary>
        [TearDown]
        public void TearDownLogger()
        {
            _inputLogger.Dispose();
        }

        /// <summary>
        /// 키보드 키·마우스 버튼·조이스틱 버튼·게임패드 버튼을 누르면 장치와 버튼을 담은 로그가 하나씩 남아야 함.
        /// </summary>
        [Test]
        public void 키보드_마우스_조이스틱_버튼을_누르면_하나씩_남긴다()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            Joystick joystick = InputSystem.AddDevice<Joystick>();
            Gamepad gamepad = InputSystem.AddDevice<Gamepad>();

            PressAndRelease(keyboard.spaceKey);
            PressAndRelease(mouse.leftButton);
            PressAndRelease(joystick.trigger);
            PressAndRelease(gamepad.buttonSouth);

            CollectionAssert.AreEqual(new[]
            {
                "[InputLogger] Pressed " + keyboard.spaceKey.path,
                "[InputLogger] Pressed " + mouse.leftButton.path,
                "[InputLogger] Pressed " + joystick.trigger.path,
                "[InputLogger] Pressed " + gamepad.buttonSouth.path,
            }, _logger.Messages, "누른 버튼마다 한 줄씩 남지 않음");
        }

        /// <summary>
        /// 누른 키에 켜진 입력 액션이 묶여 있으면 그 액션 이름(맵/액션)을 같은 줄 끝에 붙여, 무엇을 하려고 누른 것인지 보여야 함.
        /// 꺼진 액션은 붙이지 않아야 함.
        /// </summary>
        [Test]
        public void 누른_키에_묶인_켜진_액션을_붙인다()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            InputActionMap map = new InputActionMap("Debug");
            map.AddAction("ToggleInspector", binding: "<Keyboard>/i");
            InputAction disabled = new InputAction("Unused", binding: "<Keyboard>/j");
            try
            {
                map.Enable();
                PressAndRelease(keyboard.iKey);
                PressAndRelease(keyboard.jKey);

                // 소비 프로젝트의 루트 스코프가 떠 있으면 템플릿 입력 액션(System/…)도 켜져 함께 붙을 수 있으므로,
                // 줄 전체가 아니라 이 테스트가 만든 액션이 붙었는지와 꺼진 액션이 붙지 않았는지만 확인함.
                Assert.AreEqual(2, _logger.Messages.Count, "누른 키마다 한 줄씩 남지 않음: " + string.Join(" / ", _logger.Messages));
                StringAssert.StartsWith("[InputLogger] Pressed " + keyboard.iKey.path + " (action: ", _logger.Messages[0]);
                StringAssert.Contains("Debug/ToggleInspector", _logger.Messages[0], "켜진 액션이 붙지 않음");
                StringAssert.StartsWith("[InputLogger] Pressed " + keyboard.jKey.path, _logger.Messages[1]);
                StringAssert.DoesNotContain("Unused", _logger.Messages[1], "꺼진 액션이 붙음");
            }
            finally
            {
                map.Disable();
                disabled.Dispose();
                map.Dispose();
            }
        }

        /// <summary>
        /// 누르고 있는 동안 같은 상태 보고가 계속 와도, 뗄 때도 다시 남기지 않아야 함.
        /// </summary>
        [Test]
        public void 누르고_있는_동안의_보고와_뗄_때는_남기지_않는다()
        {
            Joystick joystick = InputSystem.AddDevice<Joystick>();

            Press(joystick.trigger);
            for (int i = 0; i < 5; i++)
            {
                Set(joystick.trigger, 1f);
            }

            Release(joystick.trigger);
            for (int i = 0; i < 5; i++)
            {
                Set(joystick.trigger, 0f);
            }

            Assert.AreEqual(1, _logger.Messages.Count, "누른 한 번 말고도 남김: " + string.Join(" / ", _logger.Messages));
        }

        /// <summary>
        /// 아날로그 버튼은 눌림 기준을 넘는 순간에만 남기고, 눌린 채 값이 바뀌거나 기준 아래에서 움직이는 것은 남기지 않아야 함.
        /// </summary>
        [Test]
        public void 아날로그_트리거는_눌림_기준을_넘는_순간에만_남긴다()
        {
            Gamepad gamepad = InputSystem.AddDevice<Gamepad>();

            Set(gamepad.leftTrigger, 0.3f);
            Set(gamepad.leftTrigger, 0.7f);
            Set(gamepad.leftTrigger, 0.9f);
            Set(gamepad.leftTrigger, 0.2f);
            Set(gamepad.leftTrigger, 0.8f);

            Assert.AreEqual(2, _logger.Messages.Count, "기준을 넘은 두 번만 남아야 함: " + string.Join(" / ", _logger.Messages));
        }

        /// <summary>
        /// 실제 키보드처럼 전체 상태를 보내는 이벤트에서도, A를 누른 채 B를 누르면 B만 새로 남아야 함.
        /// </summary>
        [Test]
        public void 전체_상태_이벤트에서_새로_눌린_키만_남긴다()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.A));
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.A, Key.B));
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.A, Key.B));
            InputSystem.Update();

            CollectionAssert.AreEqual(new[]
            {
                "[InputLogger] Pressed " + keyboard.aKey.path,
                "[InputLogger] Pressed " + keyboard.bKey.path,
            }, _logger.Messages, "새로 눌린 키만 한 줄씩 남지 않음");
        }

        /// <summary>
        /// 마우스 이동·스틱 움직임·터치는 버튼 입력이 아니므로 남기지 않아야 함.
        /// </summary>
        [Test]
        public void 마우스_이동과_스틱과_터치는_남기지_않는다()
        {
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            Gamepad gamepad = InputSystem.AddDevice<Gamepad>();
            InputSystem.AddDevice<Touchscreen>();

            Move(mouse.position, new Vector2(100f, 100f));
            Move(mouse.position, new Vector2(200f, 150f));
            Set(gamepad.leftStick, new Vector2(1f, 0f));
            Set(gamepad.leftStick, Vector2.zero);
            BeginTouch(1, new Vector2(50f, 50f));
            EndTouch(1, new Vector2(50f, 50f));

            Assert.AreEqual(0, _logger.Messages.Count, "버튼이 아닌 입력을 남김: " + string.Join(" / ", _logger.Messages));
        }
    }
}
