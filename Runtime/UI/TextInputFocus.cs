using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using HuliacDev.Debugging;

namespace HuliacDev.UI
{
    /// <summary>
    /// 화면의 글자 입력 칸(uGUI InputField, TMP_InputField, 로그 뷰어·런타임 인스펙터의 IMGUI 입력 칸)에 글자를 적는 중인지 알려 줌.
    /// 수식 키 없는 한 글자 단축키(디버그 D, 인스펙터 I, 마우스 M, 포커스 F 등)가 적는 글자와 함께 실행되지 않게 처리기 앞에서 확인함.
    /// 프로젝트 단축키도 같은 확인에 씀.
    /// </summary>
    public static class TextInputFocus
    {
        /// <summary>EventSystem이 고른 오브젝트가 포커스를 가진(적는 중인) 글자 입력 칸이거나, 로그 뷰어·인스펙터의 입력 칸에 적는 중인지 여부.</summary>
        public static bool IsTyping
        {
            get
            {
                if (DebugGui.IsEditingText) return true;

                EventSystem eventSystem = EventSystem.current;
                if (!eventSystem) return false;

                GameObject selected = eventSystem.currentSelectedGameObject;
                if (!selected) return false;

                if (selected.TryGetComponent(out InputField field)) return field.isFocused;
                return selected.TryGetComponent(out TMP_InputField tmpField) && tmpField.isFocused;
            }
        }
    }
}
