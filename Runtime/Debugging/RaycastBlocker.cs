using UnityEngine;
using UnityEngine.UI;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 그리지 않고 uGUI 클릭만 받는 그래픽. IMGUI로 그린 로그 뷰어·인스펙터 아래의 uGUI 버튼이 함께 눌리지 않게 막음.
    /// 투명 Image와 달리 메시를 만들지 않아 오버드로가 없음.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class RaycastBlocker : Graphic
    {
        /// <summary>메시를 비워 아무것도 그리지 않음.</summary>
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
        }
    }
}
