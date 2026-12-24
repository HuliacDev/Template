using System.Collections.Generic;
using UnityEngine;

namespace HuliacDev.Core
{
    /// <summary>
    /// 타이틀처럼 관람객을 기다리는 첫 화면(대기화면)임을 나타내는 표식. 이 화면이 보이는 동안 <see cref="InactivityTimer"/>가
    /// 시간을 재지 않아 무입력 복귀 이벤트와 move_idle_timeout 로그가 나가지 않음.
    /// <para>
    /// 대기화면이 패널이면 그 패널 오브젝트에, 별도 씬이면 그 씬의 아무 오브젝트에 붙임. 코드 연결이나 DI 등록은 필요 없음.
    /// 패널을 GameObject를 끄거나 같은 오브젝트의 CanvasGroup alpha를 0으로 해서 숨기면 보이지 않는 것으로 봄.
    /// 그 밖의 방법(부모의 CanvasGroup, 화면 밖으로 옮기기 등)으로 숨기는 패널은 이 컴포넌트 대신
    /// <see cref="InactivityTimer.SetOnIdleScreen"/>을 부름. 늘 켜져 있는 오브젝트에 붙이면 타이머가 계속 멈춰 있음.
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public class IdleScreen : MonoBehaviour
    {
        private static readonly List<IdleScreen> EnabledScreens = new List<IdleScreen>();

        /// <summary>지금 보이는 대기화면이 하나라도 있는지.</summary>
        public static bool IsAnyVisible
        {
            get
            {
                for (int i = 0; i < EnabledScreens.Count; i++)
                {
                    if (EnabledScreens[i].IsVisible) return true;
                }

                return false;
            }
        }

        /// <summary>이 대기화면이 보이는지. 컴포넌트가 켜져 있고, 같은 오브젝트에 CanvasGroup이 있으면 alpha가 0보다 커야 함.</summary>
        public bool IsVisible => isActiveAndEnabled && (!TryGetComponent(out CanvasGroup canvasGroup) || canvasGroup.alpha > 0f);

        /// <summary>
        /// 켜진 대기화면 목록에 넣음.
        /// </summary>
        protected virtual void OnEnable()
        {
            EnabledScreens.Add(this);
        }

        /// <summary>
        /// 켜진 대기화면 목록에서 뺌. 씬이 바뀌어 파괴될 때도 불림.
        /// </summary>
        protected virtual void OnDisable()
        {
            EnabledScreens.Remove(this);
        }
    }
}
