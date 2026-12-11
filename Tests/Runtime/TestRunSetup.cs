using NUnit.Framework;
using UnityEngine;
using HuliacDev.Core;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 이 어셈블리의 테스트를 모두 실행하기 전에 한 번 도는 준비 작업.
    /// </summary>
    [SetUpFixture]
    public class TestRunSetup
    {
        /// <summary>
        /// 소비 프로젝트의 루트 스코프(VContainerSettings)가 띄운 무입력 타이머를 멈춤.
        /// 테스트 중에는 입력이 없어 resetTime이 지나면 프로젝트가 첫 화면으로 돌아가려고 지금 씬을 다시 불러오는데, 그 씬에 테스트 실행기가
        /// 있어 테스트가 겹쳐 돌며 뒤의 테스트가 "Unhandled log" 등으로 한꺼번에 실패했음.
        /// </summary>
        [OneTimeSetUp]
        public void PauseProjectInactivityTimer()
        {
            foreach (InactivityTimer timer in Resources.FindObjectsOfTypeAll<InactivityTimer>())
            {
                // 씬에 있는 것만 멈춤. 에디터에서는 불러온 프리팹 에셋의 컴포넌트도 함께 나옴.
                if (timer.gameObject.scene.IsValid()) timer.Pause();
            }
        }
    }
}
