using System;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 런타임 인스펙터(기본 I 키)에 이 메서드를 부르는 버튼을 보여 줌. 매개변수 없는 메서드(인스턴스·static)에만 붙임.
    /// 현장에서 상태를 초기화하거나 연출을 다시 틀어 보는 운영용 동작에 씀.
    /// </summary>
    /// <example>
    /// <code>
    /// [InspectorButton("Replay Intro")]
    /// private void ReplayIntro() { ... }
    /// </code>
    /// </example>
    [AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class InspectorButtonAttribute : Attribute
    {
        /// <summary>버튼 글자. 비우면 메서드 이름을 띄어 쓴 것.</summary>
        public string Label { get; }

        public InspectorButtonAttribute(string label = null)
        {
            Label = label;
        }
    }
}
