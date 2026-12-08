using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HuliacDev.UI
{
    /// <summary>
    /// 옵션 패널의 탭 줄처럼 가로로만 넘기는 ScrollRect. 마우스 휠을 아래로 굴리면 오른쪽(뒤쪽 탭)으로 넘어가게 함.
    /// 기본 ScrollRect는 가로 전용일 때 세로 휠 값을 그대로 가로로 옮겨, 아래로 굴리면 왼쪽으로 가고 처음 위치에서는 움직이지 않음.
    /// </summary>
    internal sealed class TabStripScrollRect : ScrollRect
    {
        /// <summary>
        /// 세로 휠 값의 부호를 뒤집어 기본 처리에 넘기고, 다른 처리기가 같은 이벤트를 쓸 수 있도록 원래 값으로 되돌림.
        /// </summary>
        public override void OnScroll(PointerEventData data)
        {
            Vector2 original = data.scrollDelta;
            data.scrollDelta = new Vector2(original.x, -original.y);
            base.OnScroll(data);
            data.scrollDelta = original;
        }
    }
}
