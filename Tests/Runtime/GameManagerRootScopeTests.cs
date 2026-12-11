using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VContainer;
using VContainer.Unity;
using HuliacDev.App;
using HuliacDev.Core;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 루트 스코프가 씬과 함께 사라졌을 때 GameManagerBase가 알리는지 검증.
    ///
    /// 배경: RootLifetimeScope를 씬에 두면 씬이 바뀔 때 컨테이너가 정리되는데, 씬을 넘어 남는 매니저는 정리된 입력 액션과
    /// 이벤트 브로커를 들고 있어 단축키와 무입력 복귀가 아무 흔적 없이 멈췄음.
    /// </summary>
    public class GameManagerRootScopeTests
    {
        private class TestGameManager : GameManagerBase
        {
            /// <summary>
            /// 싱글톤 검사를 건너뜀. 소비 프로젝트의 루트 스코프가 띄운 GameManager가 있으면 이 매니저가 중복으로 파괴되기 때문임.
            /// </summary>
            protected override void Awake()
            {
            }

            /// <summary>
            /// 설정 파일을 읽지 않도록 시작 처리를 건너뜀.
            /// </summary>
            protected override void Start()
            {
            }
        }

        private class TestRootScope : RootLifetimeScope
        {
            /// <summary>
            /// 테스트 씬에 없는 SystemCanvas를 빼고 입력 액션만 등록함.
            /// </summary>
            protected override void ConfigureCoreComponents(IContainerBuilder builder)
            {
                builder.Register(_ => new TemplateInputActions(), Lifetime.Singleton);
            }

            /// <summary>
            /// 네트워크 감시를 띄우지 않음.
            /// </summary>
            protected override void ConfigureNetwork(IContainerBuilder builder)
            {
            }

            /// <summary>
            /// 창 포커스 복구를 띄우지 않음.
            /// </summary>
            protected override void ConfigureWindowFocus(IContainerBuilder builder)
            {
            }

            /// <summary>
            /// 자동 재시작 감시를 띄우지 않음.
            /// </summary>
            protected override void ConfigureAutoRestart(IContainerBuilder builder)
            {
            }
        }

        private GameObject _scopeGo;
        private GameObject _managerGo;
        private TestRootScope _rootScope;
        private TestGameManager _manager;

        /// <summary>
        /// 씬에 둔 루트 스코프와 매니저를 만듦.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _managerGo = new GameObject("TestGameManager");
            _manager = _managerGo.AddComponent<TestGameManager>();
            _scopeGo = new GameObject("TestRootScope");
            _rootScope = _scopeGo.AddComponent<TestRootScope>();
        }

        /// <summary>
        /// 남은 매니저와 스코프를 지움.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_managerGo) Object.DestroyImmediate(_managerGo);
            if (_scopeGo) Object.DestroyImmediate(_scopeGo);
        }

        /// <summary>
        /// 루트 스코프가 살아 있으면 아무것도 남기지 않고, 파괴된 뒤에는 씬이 여러 번 바뀌어도 오류를 한 번만 남겨야 함.
        /// </summary>
        [Test]
        public void 루트_스코프가_파괴되면_오류를_한_번만_남긴다()
        {
            _rootScope.Container.Inject(_manager);
            _manager.ReportDestroyedRootScope();
            LogAssert.NoUnexpectedReceived();

            Object.DestroyImmediate(_scopeGo);

            LogAssert.Expect(LogType.Error, new Regex("RootLifetimeScope was destroyed by a scene change"));
            _manager.ReportDestroyedRootScope();
            _manager.ReportDestroyedRootScope();
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 매니저를 주입한 씬 스코프만 사라지고 루트 스코프가 남아 있으면 단축키와 이벤트가 동작하므로 오류를 남기지 않아야 함.
        /// 그 뒤 루트 스코프까지 사라지면 남겨야 함(씬 스코프가 주입해도 부모의 루트 스코프를 지켜봄).
        /// </summary>
        [Test]
        public void 씬_스코프만_파괴되면_오류를_남기지_않는다()
        {
            LifetimeScope sceneScope = _rootScope.CreateChild();
            sceneScope.Container.Inject(_manager);

            Object.DestroyImmediate(sceneScope.gameObject);

            _manager.ReportDestroyedRootScope();
            LogAssert.NoUnexpectedReceived();

            Object.DestroyImmediate(_scopeGo);

            LogAssert.Expect(LogType.Error, new Regex("RootLifetimeScope was destroyed by a scene change"));
            _manager.ReportDestroyedRootScope();
        }
    }
}
