using UnityEngine;

namespace HuliacDev.Video
{
    /// <summary>
    /// Unity 백엔드의 VideoPlayer가 붙은 자식 오브젝트가 다시 켜졌음을 백엔드에 알림.
    /// <para>
    /// VideoPlayer는 오브젝트가 꺼지면 준비가 풀리므로 켜질 때 다시 준비해야 함. 재생기(MediaPlayer) 컴포넌트가 꺼져 있어도
    /// 이 오브젝트만 켜지면 돌도록 VideoPlayer와 같은 오브젝트에 붙임. OnEnable 때는 VideoPlayer가 아직 켜지지 않았을 수 있어 표시만 남기고,
    /// 다시 준비는 이 컴포넌트의 Update와 백엔드 Update 가운데 먼저 도는 쪽에서 한 번 함(MediaPlayer.Update와의 순서에 상관없이 다른 처리보다 먼저).
    /// </para>
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class UnityVideoHost : MonoBehaviour
    {
        private UnityVideoBackend _backend;

        /// <summary>
        /// 알릴 백엔드를 정함. 붙일 때 불리는 첫 OnEnable은 처음 준비이므로 그 뒤에 부름.
        /// </summary>
        public void Bind(UnityVideoBackend backend)
        {
            _backend = backend;
        }

        /// <summary>
        /// 다시 켜졌음을 백엔드에 표시함. 백엔드를 정하기 전(붙일 때)은 처음 준비라 무시함.
        /// </summary>
        private void OnEnable()
        {
            if (_backend != null) _backend.ReportHostEnabled();
        }

        /// <summary>
        /// 백엔드가 아직 다시 준비하지 않았으면 함. MediaPlayer 컴포넌트가 꺼져 백엔드 Update가 돌지 않을 때를 위한 것.
        /// </summary>
        private void Update()
        {
            if (_backend != null) _backend.HandleHostEnabled();
        }
    }
}
