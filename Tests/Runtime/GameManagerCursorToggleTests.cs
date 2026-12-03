using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using HuliacDev.Core;

namespace HuliacDev.Tests
{
    /// <summary>
    /// GameManagerBase의 커서 토글(M 키) 상태 표시 검증.
    ///
    /// 배경: 원격 제어 프로그램으로 보면 커서가 실제 화면과 다르게 그려질 수 있어, 키를 누른 결과를
    /// 화면 위쪽 상태 표시로 확인하게 함. 표시용 오버레이는 씬을 넘어 유지되므로 매니저와 함께 사라져야 함.
    /// </summary>
    public class GameManagerCursorToggleTests
    {
        private const string OverlayName = "CursorStatusOverlay";

        private class TestGameManager : GameManagerBase
        {
            /// <summary>
            /// 싱글톤 검사를 건너뜀. 소비 프로젝트의 LifetimeScope가 테스트 씬에 GameManager를 먼저 띄우면
            /// 이 매니저가 중복으로 판정되어 파괴 예약되고, 토글 전에 OnDestroy가 끝나 그 뒤 토글로 만든 오버레이가
            /// 정리되지 않고 남음.
            /// </summary>
            protected override void Awake()
            {
            }

            /// <summary>
            /// 주입 없이 설정 로드가 오류 로그를 남기지 않도록 시작 처리를 건너뜀.
            /// </summary>
            protected override void Start()
            {
            }
        }

        private GameObject _go;
        private TestGameManager _manager;
        private bool _savedCursorVisible;

        /// <summary>
        /// 커서 상태를 저장하고 매니저를 만듦. 파괴할 때 OnDestroy가 불리도록 켜진 오브젝트에 붙임.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _savedCursorVisible = Cursor.visible;

            _go = new GameObject("TestGameManager");
            _manager = _go.AddComponent<TestGameManager>();
        }

        /// <summary>
        /// 남은 매니저와 오버레이를 지우고 커서 상태를 원래대로 돌림.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_go) Object.DestroyImmediate(_go);

            StatusMessageOverlay[] overlays = Resources.FindObjectsOfTypeAll<StatusMessageOverlay>();
            for (int i = 0; i < overlays.Length; i++)
            {
                if (overlays[i] && overlays[i].gameObject.name == OverlayName)
                {
                    Object.DestroyImmediate(overlays[i].gameObject);
                }
            }

            Cursor.visible = _savedCursorVisible;
        }

        /// <summary>
        /// 이름이 커서 상태 표시인 오버레이 개수를 셈.
        /// </summary>
        private static int CountCursorOverlays()
        {
            int count = 0;
            StatusMessageOverlay[] overlays = Resources.FindObjectsOfTypeAll<StatusMessageOverlay>();
            for (int i = 0; i < overlays.Length; i++)
            {
                if (overlays[i] && overlays[i].gameObject.name == OverlayName)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// 토글할 때마다 커서 표시가 뒤집히고, 상태 표시 오버레이는 처음 한 번만 만들어 다시 씀.
        /// </summary>
        [Test]
        public void 토글하면_커서가_뒤집히고_오버레이는_하나만_만든다()
        {
            Cursor.visible = false;

            _manager.ToggleCursorVisibility();
            Assert.IsTrue(Cursor.visible, "숨김에서 토글했는데 커서가 보이지 않음");
            Assert.AreEqual(1, CountCursorOverlays(), "첫 토글에 상태 표시 오버레이를 만들지 않음");

            _manager.ToggleCursorVisibility();
            Assert.IsFalse(Cursor.visible, "보임에서 토글했는데 커서가 숨겨지지 않음");
            Assert.AreEqual(1, CountCursorOverlays(), "토글할 때마다 오버레이를 새로 만듦");
        }

        /// <summary>
        /// 매니저가 파괴되면 씬을 넘어 유지되던 상태 표시 오버레이도 함께 파괴됨.
        /// </summary>
        [UnityTest]
        public IEnumerator 매니저를_파괴하면_오버레이도_파괴된다()
        {
            _manager.ToggleCursorVisibility();
            Assert.AreEqual(1, CountCursorOverlays(), "토글했는데 오버레이가 없음");

            Object.Destroy(_go);
            yield return null;
            yield return null;

            Assert.AreEqual(0, CountCursorOverlays(), "매니저가 사라졌는데 오버레이가 남음");
        }
    }
}
