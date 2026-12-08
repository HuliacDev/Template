using System;
using UnityEngine;

namespace HuliacDev.UI
{
    /// <summary>
    /// 옵션 패널 항목 줄이 보이는 동안 매 프레임(LateUpdate)과, 보이기 시작하거나 숨는 때를 항목에 알림.
    /// 미리보기 그림을 새로 받고, 보이게 한 비밀 값을 줄이 숨을 때 다시 가리는 데 씀.
    /// 줄은 패널을 닫거나 다른 탭·서브 탭을 고르면 숨음.
    /// </summary>
    internal sealed class OptionsRowEvents : MonoBehaviour
    {
        /// <summary>줄이 보이는 동안 매 프레임 불림.</summary>
        public Action Updated;

        /// <summary>줄이 보이기 시작하면 true, 숨으면 false로 불림.</summary>
        public Action<bool> VisibleChanged;

        private void OnEnable()
        {
            VisibleChanged?.Invoke(true);
        }

        private void LateUpdate()
        {
            Updated?.Invoke();
        }

        private void OnDisable()
        {
            VisibleChanged?.Invoke(false);
        }
    }
}
