using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using MessagePipe;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using HuliacDev.App;
using HuliacDev.Core;
using HuliacDev.Data;
using HuliacDev.Utils;

namespace HuliacDev.Tests
{
    /// <summary>
    /// InactivityTimer의 타임아웃 발동/미발동 조건 검증.
    ///
    /// Settings.json 비동기 로드(AppSettingsProvider/DI)를 거치지 않고, UIManagerTests와
    /// 동일하게 리플렉션으로 설정 로드 완료 상태(_isEnabled/_timeoutSeconds)를 직접
    /// 주입하여 파일 I/O·DI 컨테이너 없이 Update() 타임아웃 로직만 검증함.
    /// 메시지 파이프 퍼블리셔도 전체 DI 컨테이너 없이, Publish 시 콜백만 실행하는
    /// 최소 테스트 더블(FakePublisher)을 리플렉션으로 주입해 검증함.
    ///
    /// InactivityTimer는 InputSystem.onEvent로 모든 장치의 입력을 받아 타이머를 초기화하므로,
    /// 테스트 중 실제 마우스·키보드 입력이 들어오면 타이머가 초기화되어 결과가 흔들렸음
    /// (예: 타임아웃 뒤 입력이 들어와 이벤트가 다시 발동). InputTestFixture로 실제 장치 입력을
    /// 차단한 가상 입력 환경에서 실행하고, 입력 초기화 동작은 가상 키보드로 직접 검증함.
    /// InputTestFixture를 상속해, 이 클래스의 SetUp이 실패해도 픽스처의 TearDown은 실행되어
    /// Input System이 가상 환경에 남지 않게 함(NUnit은 SetUp이 성공한 단계의 TearDown만 실행함).
    /// </summary>
    public class InactivityTimerTests : InputTestFixture
    {
        private static readonly BindingFlags Nonpublic = BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>
        /// 발동 지연을 검증하는 테스트의 타임아웃(초). 에디터 부하로 프레임이 튀어도 결과가 흔들리지 않도록
        /// 대기 시간과 넉넉한 차이를 둠.
        /// </summary>
        private const float DelayCheckTimeoutSeconds = 1f;

        /// <summary>
        /// 발동 지연 검증의 대기 시간(초). 두 번 기다리면 원래 기준으로는 타임아웃을 넘기지만(1.2 &gt; 1.0)
        /// 초기화 기준으로는 넘기지 않아(0.6 &lt; 1.0), 양쪽 모두 0.4초의 여유가 있음.
        /// </summary>
        private const float DelayCheckWaitSeconds = 0.6f;

        /// <summary>
        /// 장치 보고를 계속 보내면서 발동을 기다리는 테스트의 타임아웃(초). 보고가 활동으로 잘못 잡히면 발동하지 않음.
        /// </summary>
        private const float ReportCheckTimeoutSeconds = 0.3f;

        private GameObject _go;
        private InactivityTimer _timer;
        private bool _invoked;

        /// <summary> Publish 호출을 콜백으로만 전달하는 최소 IPublisher 테스트 더블. </summary>
        private class FakePublisher : IPublisher<InactivityTimeoutEvent>
        {
            private readonly Action _onPublish;

            public FakePublisher(Action onPublish)
            {
                _onPublish = onPublish;
            }

            public void Publish(InactivityTimeoutEvent message)
            {
                _onPublish();
            }
        }

        /// <summary> 받은 로그 문장을 모아 두는 최소 ILogger 테스트 더블. </summary>
        private class RecordingLogger : ILogger<InactivityTimer>
        {
            private readonly List<string> _messages = new List<string>();

            public int CountContaining(string text) => _messages.FindAll(message => message.Contains(text)).Count;

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception,
                Func<TState, Exception, string> formatter)
            {
                _messages.Add(formatter(state, exception));
            }
        }

        /// <summary> 몇 프레임 뒤에 타이머를 켠 설정을 돌려주는 설정 제공자. 파일을 읽는 동안을 흉내 냄. </summary>
        private class DelayedSettingsProvider : AppSettingsProvider
        {
            public override async UniTask<Settings> GetAsync(CancellationToken cancellationToken = default)
            {
                await UniTask.DelayFrame(3, cancellationToken: cancellationToken);
                return new Settings { useInactivityTimer = true, resetTime = 90f };
            }
        }

        /// <summary>
        /// 테스트용 타이머를 만듦. 기반 클래스(InputTestFixture)의 Setup이 먼저 실행되어 가상 입력 환경이
        /// 준비된 뒤이므로, 타이머의 OnEnable에서 걸리는 InputSystem.onEvent 구독도 가상 환경에 걸림.
        /// </summary>
        [SetUp]
        public void SetUpTimer()
        {
            // 실제 장치가 남아 있으면 격리가 깨진 것(예: 픽스처 적용 방식이 바뀜)이므로 바로 드러나게 함.
            Assert.AreEqual(0, InputSystem.devices.Count, "가상 입력 환경에 실제 입력 장치가 남아 있음");

            SingletonGuard<InactivityTimer>.ResetForTesting();
            _go = new GameObject("InactivityTimerTests");
            _timer = _go.AddComponent<InactivityTimer>();
            _invoked = false;

            typeof(InactivityTimer).GetField("_publisher", Nonpublic)
                .SetValue(_timer, new FakePublisher(() => _invoked = true));
        }

        /// <summary>
        /// 타이머를 파괴해 onEvent 구독을 해제함. 실제 입력 환경 복원은 이후 기반 클래스의 TearDown이 담당함.
        /// </summary>
        [TearDown]
        public void TearDownTimer()
        {
            if (_go) UnityEngine.Object.DestroyImmediate(_go);
            SingletonGuard<InactivityTimer>.ResetForTesting();
        }

        /// <summary>
        /// useInactivityTimer가 false인 경우(=_isEnabled 미설정)에는 시간이 아무리 지나도
        /// 이벤트가 발동하면 안 됨.
        /// </summary>
        [UnityTest]
        public IEnumerator 비활성_상태면_시간이_지나도_이벤트가_발동하지_않는다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            SetTimeout(0.05f, isEnabled: false);

            await UniTask.Delay(TimeSpan.FromSeconds(0.2), DelayType.UnscaledDeltaTime);

            Assert.IsFalse(_invoked, "비활성 상태인데 타임아웃 이벤트가 발동함");
        });

        /// <summary>
        /// 활성 상태에서 설정된 시간만큼 입력이 없으면 이벤트가 정확히 한 번 발동해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 활성_상태에서_설정_시간이_지나면_이벤트가_한번_발동한다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            SetTimeout(0.05f, isEnabled: true);

            await AwaitInvocation();

            Assert.IsTrue(_invoked, "제한 시간을 넘겼는데도 타임아웃 이벤트가 발동하지 않음");

            // 재입력(ResetTimer) 없이는 다시 발동하지 않아야 함(대기 화면에서 반복 발동 방지).
            _invoked = false;
            await UniTask.Delay(TimeSpan.FromSeconds(0.2), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "타임아웃 이후 재입력 없이 이벤트가 다시 발동함");
        });

        /// <summary>
        /// 타임아웃 전에 ResetTimer(입력 감지 시뮬레이션)를 호출하면 발동이 그만큼 늦춰져야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 타임아웃_전_ResetTimer_호출시_발동이_늦춰진다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            _timer.ResetTimer();

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "ResetTimer 이후에도 원래 시간 기준으로 발동함");

            await AwaitInvocation();
            Assert.IsTrue(_invoked, "ResetTimer 이후 재설정된 시간이 지났는데도 발동하지 않음");
        });

        /// <summary>
        /// 타임아웃 전에 실제 입력 장치 이벤트(가상 키보드 입력)가 들어오면 InputSystem.onEvent를 통해
        /// 타이머가 초기화되어 발동이 그만큼 늦춰져야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 입력_이벤트가_들어오면_발동이_늦춰진다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            PressAndRelease(keyboard.spaceKey);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "입력 이벤트 이후에도 원래 시간 기준으로 발동함(입력이 타이머를 초기화하지 않음)");

            await AwaitInvocation();
            Assert.IsTrue(_invoked, "입력 이후 재설정된 시간이 지났는데도 발동하지 않음");
        });

        /// <summary>
        /// 값이 바뀐 입력만 활동으로 보게 바꾼 뒤에도, 전시물의 주 입력인 터치와 마우스 이동은 활동으로 봐야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 터치와_마우스_이동이_들어오면_발동이_늦춰진다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            InputSystem.AddDevice<Touchscreen>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            BeginTouch(1, new Vector2(50f, 50f));
            EndTouch(1, new Vector2(50f, 50f));

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "터치했는데 원래 시간 기준으로 발동함");

            Move(mouse.position, new Vector2(100f, 100f));

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "마우스를 움직였는데 터치 기준 시간으로 발동함");

            await AwaitInvocation();
            Assert.IsTrue(_invoked, "마우스를 움직인 뒤 재설정된 시간이 지났는데도 발동하지 않음");
        });

        /// <summary>
        /// 마우스 휠을 같은 방향으로 한 칸씩 계속 굴려도 칸마다 활동으로 봐야 함. 휠 값은 이벤트 없이 프레임마다 0으로 돌아가므로,
        /// 마지막 활동 값과 비교하면 두 번째 칸부터 놓침.
        /// </summary>
        [UnityTest]
        public IEnumerator 마우스_휠을_같은_방향으로_계속_굴리면_발동이_늦춰진다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Set(mouse.scroll, new Vector2(0f, 120f));

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Set(mouse.scroll, new Vector2(0f, 120f));

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "같은 방향 두 번째 휠 칸을 활동으로 보지 않아 첫 칸 기준으로 발동함");

            await AwaitInvocation();
            Assert.IsTrue(_invoked, "휠을 굴린 뒤 재설정된 시간이 지났는데도 발동하지 않음");
        });

        /// <summary>
        /// 조이스틱이 아무도 만지지 않는 동안에도 같은 상태를 주기적으로 보내면, 값이 바뀌지 않았으므로 활동으로 보지 않고
        /// 제한 시간이 지나 발동해야 함. 예전에는 보고마다 타이머가 초기화되어 조이스틱을 꽂아 두면 영영 발동하지 않았음.
        /// </summary>
        [UnityTest]
        public IEnumerator 조이스틱이_같은_상태를_계속_보내도_발동한다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            Joystick joystick = InputSystem.AddDevice<Joystick>();
            SetTimeout(ReportCheckTimeoutSeconds, isEnabled: true);

            // 실제 USB 조이스틱처럼 장치 전체 상태를 담은 보고(StateEvent)를 보냄. Set은 컨트롤 하나만 담은 DeltaStateEvent를 보냄.
            await SendReportsUntilInvoked(() => QueueFullStateReport(joystick));

            Assert.IsTrue(_invoked, "같은 상태 보고만 왔는데 타이머가 초기화되어 발동하지 않음");
        });

        /// <summary>
        /// 상태를 직접 해석하는 게임패드(DualShock4 등)도 같은 상태 보고만 오면 활동으로 보지 않아야 함.
        /// 이 장치들은 손대지 않아도 보고를 계속 보내므로, 터치처럼 모든 이벤트를 활동으로 보면 무입력 복귀가 막힘.
        /// </summary>
        [UnityTest]
        public IEnumerator DualShock4가_같은_상태를_계속_보내도_발동한다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            Gamepad gamepad = InputSystem.AddDevice<UnityEngine.InputSystem.DualShock.DualShock4GamepadHID>();
            SetTimeout(ReportCheckTimeoutSeconds, isEnabled: true);

            // DualShock4는 컨트롤 하나만 담은 DeltaStateEvent를 onEvent 전에 버리므로 장치 전체 상태 보고를 보냄.
            await SendReportsUntilInvoked(() => QueueFullStateReport(gamepad));

            Assert.IsTrue(_invoked, "DualShock4의 같은 상태 보고가 타이머를 초기화해 발동하지 않음");
        });

        /// <summary>
        /// 손대지 않은 축 값이 문턱보다 작게 흔들리는 것(아날로그 잡음)도 활동으로 보지 않아야 함.
        /// 데드존이 없는 축을 쓰려고 게임패드 트리거로 확인함.
        /// </summary>
        [UnityTest]
        public IEnumerator 축_값이_조금씩_흔들리기만_하면_발동한다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            Gamepad gamepad = InputSystem.AddDevice<Gamepad>();
            SetTimeout(ReportCheckTimeoutSeconds, isEnabled: true);

            bool isHigh = false;
            await SendReportsUntilInvoked(() =>
            {
                isHigh = !isHigh;
                Set(gamepad.leftTrigger, isHigh ? 0.05f : 0f);
            });

            Assert.IsTrue(_invoked, "문턱보다 작은 축 흔들림이 타이머를 초기화해 발동하지 않음");
        });

        /// <summary>
        /// 축을 천천히 움직여 보고 하나하나의 변화는 문턱보다 작아도, 마지막 활동 때보다 문턱 이상 움직였으면 활동으로 봐야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 축을_천천히_움직이면_발동이_늦춰진다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            Gamepad gamepad = InputSystem.AddDevice<Gamepad>();
            SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            for (int step = 1; step <= 15; step++)
            {
                Set(gamepad.leftTrigger, step * 0.02f);
            }

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "축을 천천히 움직였는데 활동으로 보지 않아 원래 시간 기준으로 발동함");

            await AwaitInvocation();
            Assert.IsTrue(_invoked, "축을 움직인 뒤 재설정된 시간이 지났는데도 발동하지 않음");
        });

        /// <summary>
        /// 키를 누른 채 장치가 리셋되면(포커스를 잃을 때 등) 다음에 같은 키를 누르는 순간도 활동으로 봐야 함.
        /// 리셋은 onEvent 없이 상태만 바꾸므로, 기준값을 그대로 두면 눌림(1)과 기준값(1)이 같아 놓침.
        /// </summary>
        [UnityTest]
        public IEnumerator 장치가_리셋된_뒤_같은_키를_다시_누르면_발동이_늦춰진다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);

            // [UnityTest] 에서 Press는 이벤트를 큐에만 넣으므로, 눌림을 적용한 뒤 리셋해야 "누른 채 리셋"이 됨.
            Press(keyboard.spaceKey);
            InputSystem.Update();
            Assert.IsTrue(keyboard.spaceKey.isPressed, "리셋 전에 키가 눌린 상태가 아님");
            InputSystem.ResetDevice(keyboard);
            Assert.IsFalse(keyboard.spaceKey.isPressed, "리셋 뒤에도 키가 눌린 상태임");

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Press(keyboard.spaceKey);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "리셋 뒤 다시 누른 키를 활동으로 보지 않아 처음 누른 기준으로 발동함");

            await AwaitInvocation();
            Assert.IsTrue(_invoked, "키를 누른 뒤 재설정된 시간이 지났는데도 발동하지 않음");
        });

        /// <summary>
        /// 조이스틱 버튼을 누르면 활동으로 보고 발동이 늦춰져야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 조이스틱_버튼을_누르면_발동이_늦춰진다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            Joystick joystick = InputSystem.AddDevice<Joystick>();
            SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            PressAndRelease(joystick.trigger);

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "조이스틱 버튼을 눌렀는데 원래 시간 기준으로 발동함");

            await AwaitInvocation();
            Assert.IsTrue(_invoked, "버튼을 누른 뒤 재설정된 시간이 지났는데도 발동하지 않음");
        });

        /// <summary>
        /// Pause() 중에는 시간이 아무리 지나도(=영상 재생처럼 긴 무입력 구간) 발동하면 안 됨.
        /// </summary>
        [UnityTest]
        public IEnumerator Pause_중에는_시간이_지나도_이벤트가_발동하지_않는다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            SetTimeout(0.05f, isEnabled: true);
            _timer.Pause();

            await UniTask.Delay(TimeSpan.FromSeconds(0.2), DelayType.UnscaledDeltaTime);

            Assert.IsFalse(_invoked, "Pause 중인데 타임아웃 이벤트가 발동함");
        });

        /// <summary>
        /// Resume()은 정지 중 흐른 실제 시간을 그대로 반영하지 않고 재개 시점을 새 활동으로
        /// 취급해야 함. 그렇지 않으면 영상이 끝나자마자 곧바로 타임아웃되어 버림.
        /// </summary>
        [UnityTest]
        public IEnumerator Resume_직후에는_바로_발동하지_않고_전체_시간이_다시_주어진다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);
            _timer.Pause();

            // Pause 중 타임아웃 시간보다 훨씬 긴 시간이 흐름(긴 영상 재생 시뮬레이션).
            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckTimeoutSeconds * 1.5f), DelayType.UnscaledDeltaTime);

            _timer.Resume();

            await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "Resume 직후 곧바로 타임아웃됨 - 정지 중 흐른 시간이 그대로 반영된 것으로 보임");

            await AwaitInvocation();
            Assert.IsTrue(_invoked, "Resume 이후 재설정된 시간이 지났는데도 발동하지 않음");
        });

        /// <summary>
        /// 대기화면 패널이 보이는 동안에는 발동하지 않고, 숨기면(GameObject 끄기) 그때부터 전체 시간을 다시 재야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 대기화면이_보이는_동안_발동하지_않고_숨기면_전체_시간을_다시_잰다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            GameObject screen = new GameObject("IdleScreen", typeof(IdleScreen));
            try
            {
                SetTimeout(DelayCheckTimeoutSeconds, isEnabled: true);
                await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds * 2f), DelayType.UnscaledDeltaTime);
                Assert.IsTrue(_timer.IsOnIdleScreen, "대기화면이 보이는데 대기 상태가 아님");
                Assert.IsFalse(_invoked, "대기화면인데 타임아웃 이벤트가 발동함");

                screen.SetActive(false);
                await UniTask.Delay(TimeSpan.FromSeconds(DelayCheckWaitSeconds), DelayType.UnscaledDeltaTime);
                Assert.IsFalse(_invoked, "대기화면을 벗어난 뒤 전체 시간이 다시 주어지지 않음");

                await AwaitInvocation();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(screen);
            }
        });

        /// <summary>
        /// CanvasGroup 투명도로 숨기는 패널은 오브젝트가 켜져 있어도 alpha가 0이면 대기화면이 아닌 것으로 봐야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 대기화면의_CanvasGroup_alpha가_0이면_발동한다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            GameObject screen = new GameObject("IdleScreen", typeof(CanvasGroup), typeof(IdleScreen));
            try
            {
                SetTimeout(0.05f, isEnabled: true);
                await UniTask.Delay(TimeSpan.FromSeconds(0.2), DelayType.UnscaledDeltaTime);
                Assert.IsFalse(_invoked, "대기화면이 보이는데 타임아웃 이벤트가 발동함");

                Assert.IsTrue(screen.TryGetComponent(out CanvasGroup canvasGroup));
                canvasGroup.alpha = 0f;
                await AwaitInvocation();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(screen);
            }
        });

        /// <summary>
        /// 영상이 끝나 Resume()을 불러도 대기화면의 멈춤은 풀리지 않고, Pause() 중에 대기화면을 벗어나도 Pause는 풀리지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 대기화면과_Pause는_서로의_멈춤을_풀지_않는다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            SetTimeout(0.05f, isEnabled: true);
            _timer.SetOnIdleScreen(true);
            _timer.Pause();
            _timer.Resume();

            await UniTask.Delay(TimeSpan.FromSeconds(0.2), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "Resume이 대기화면의 멈춤까지 풀어 타임아웃 이벤트가 발동함");

            _timer.Pause();
            _timer.SetOnIdleScreen(false);
            await UniTask.Delay(TimeSpan.FromSeconds(0.2), DelayType.UnscaledDeltaTime);
            Assert.IsFalse(_invoked, "대기화면을 벗어나면서 Pause까지 풀려 타임아웃 이벤트가 발동함");

            _timer.Resume();
            await AwaitInvocation();
        });

        /// <summary>
        /// 타임아웃으로 대기화면에 돌아온 뒤에는 입력이 없어도(장치 신호 등으로) 대기화면을 벗어나면 다시 발동해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 타임아웃_뒤_대기화면을_거쳐_벗어나면_다시_발동한다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            SetTimeout(0.05f, isEnabled: true);
            await AwaitInvocation();

            _invoked = false;
            _timer.SetOnIdleScreen(true);
            await UniTask.DelayFrame(2);
            _timer.SetOnIdleScreen(false);
            await AwaitInvocation();
        });

        /// <summary>
        /// 앱을 켤 때 이미 대기화면이면 설정을 읽기 전부터 보이더라도, 타이머가 켜진 뒤 대기화면 로그가 한 번 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 설정을_읽기_전부터_대기화면이면_읽은_뒤_로그를_한번_남긴다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingDependencyLog();
            await UniTask.DelayFrame(2);

            RecordingLogger logger = new RecordingLogger();
            using (DelayedSettingsProvider provider = new DelayedSettingsProvider())
            {
                _timer.Construct(new FakePublisher(() => _invoked = true), logger, provider);
                _timer.SetOnIdleScreen(true);
                // 주입 없이 이미 끝난 Start를 주입한 뒤 다시 불러 설정 로드를 시작함.
                typeof(InactivityTimer).GetMethod("Start", Nonpublic).Invoke(_timer, null);

                await UniTask.WaitUntil(() => _timer.IsEnabled)
                    .AwaitWithRealtimeTimeout(3f, "제한 시간 3초 내에 타이머가 켜지지 않음");
                await UniTask.DelayFrame(3);

                Assert.AreEqual(1, logger.CountContaining("Idle screen shown"), "대기화면 로그 개수가 다름");
            }
        });

        /// <summary>
        /// 대기화면을 한 번도 알리지 않은 채 타임아웃되면 경고를 한 번만 남기고, 알린 적이 있으면 남기지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 대기화면을_알린_적이_없을_때만_타임아웃에_경고를_남긴다([Values(false, true)] bool hasIdleScreen) => UniTask.ToCoroutine(async () =>
        {
            // 주입 없이 Start가 끝난 뒤에 로거를 넣어, 미주입 오류가 늘 콘솔로 남게 함.
            ExpectMissingDependencyLog();
            await UniTask.DelayFrame(2);

            RecordingLogger logger = new RecordingLogger();
            typeof(InactivityTimer).GetField("_logger", Nonpublic).SetValue(_timer, logger);
            SetTimeout(0.05f, isEnabled: true);

            if (hasIdleScreen)
            {
                _timer.SetOnIdleScreen(true);
                await UniTask.DelayFrame(2);
                _timer.SetOnIdleScreen(false);
            }

            await AwaitInvocation();
            _invoked = false;
            _timer.ResetTimer();
            await AwaitInvocation();
            Assert.AreEqual(hasIdleScreen ? 0 : 1, logger.CountContaining("no idle screen"), "대기화면 미지정 경고 개수가 다름");
        });

        /// <summary>
        /// DI 없이 AddComponent로 생성하므로 Construct()가 호출되지 않아 Start()에서
        /// "Dependencies were not injected" 폴백 에러 로그가 항상 발생함(정상 동작).
        /// [SetUp](동기 메서드)에서 기대하면 Start()가 아직 실행되지 않은 시점(프레임 경계 전)에
        /// 검증돼 "로그가 나타나지 않음"으로 실패하므로, 첫 await 전인 각 테스트 코루틴
        /// 시작부에서 기대하여 Test 스텝 안에서 검증되도록 함.
        /// </summary>
        private void ExpectMissingDependencyLog()
        {
            LogAssert.Expect(LogType.Error, new Regex("Dependencies were not injected"));
        }

        private void SetTimeout(float seconds, bool isEnabled)
        {
            typeof(InactivityTimer).GetField("_timeoutSeconds", Nonpublic).SetValue(_timer, seconds);
            typeof(InactivityTimer).GetField("_isEnabled", Nonpublic).SetValue(_timer, isEnabled);
            _timer.ResetTimer();
        }

        /// <summary>
        /// 장치의 지금 상태를 그대로 담은 전체 상태 보고(StateEvent)를 큐에 넣음. 손대지 않은 실제 장치가 주기적으로 보내는 보고를 흉내 냄.
        /// QueueEvent가 이벤트를 큐로 복사하므로 버퍼는 바로 해제해도 됨.
        /// </summary>
        private static void QueueFullStateReport(InputDevice device)
        {
            using (StateEvent.From(device, out InputEventPtr eventPtr))
            {
                InputSystem.QueueEvent(eventPtr);
            }
        }

        /// <summary>
        /// 발동하거나 제한 시간이 지날 때까지 매 프레임 장치 보고를 보냄. 실제 장치가 상태를 주기적으로 보내는 것을 흉내 냄.
        /// </summary>
        private async UniTask SendReportsUntilInvoked(Action sendReport, float timeoutSeconds = 3f)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!_invoked && Time.realtimeSinceStartup < deadline)
            {
                sendReport();
                await UniTask.Yield();
            }
        }

        /// <summary>
        /// 타임아웃 이벤트가 발동할 때까지 기다리되, 결함이 있는 구현에서 무한 대기로 멈추지 않도록 공통 실시간 제한 시간을 씀.
        /// </summary>
        private UniTask AwaitInvocation(float timeoutSeconds = 3f)
        {
            return UniTask.WaitUntil(() => _invoked)
                .AwaitWithRealtimeTimeout(timeoutSeconds, $"제한 시간 {timeoutSeconds}초 내에 타임아웃 이벤트가 발동하지 않음");
        }
    }
}
