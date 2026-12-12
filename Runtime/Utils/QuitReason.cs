using UnityEngine;

namespace HuliacDev.Utils
{
    /// <summary>
    /// 앱 종료를 요청한 주체와 넘길 종료 코드, 종료가 진행 중인지를 기록해두는 정적 상태.
    /// <para>
    /// Application.wantsToQuit 자체는 "누가" 종료를 요청했는지 알려주지 않음. 그래서 종료를
    /// 직접 발동시키는 쪽(프로젝트 코드, AutoRestartWatchdog.TryRequestRestart)이 Application.Quit()을 부르기
    /// 직전에 여기 자기 이름을 기록해두면, ApiManagerBase가 종료 로그 메시지에 그대로 반영함.
    /// </para>
    /// <para>
    /// 종료 코드도 같은 이유로 여기 기록함. ApiManagerBase는 종료 로그를 보내려고 종료를 한 번 미뤘다가
    /// 다시 끝내는데, Unity는 처음 Application.Quit(코드)에 넘긴 값을 알려주지 않으므로 이 값으로 끝냄.
    /// 0이 아닌 코드로 끝내려면 Set(reason, exitCode)를 부른 뒤 Application.Quit(exitCode)를 부를 것
    /// (Application.Quit(코드)만 부르면 ApiManagerBase가 있거나 AutoRestartWatchdog가 Alt+F4로 보고 미룰 때 종료 코드가 바뀜).
    /// </para>
    /// <para>
    /// 아무도 기록하지 않은 채 종료되는 경우(Alt+F4, 창 닫기 버튼처럼 OS가 직접 발생시키는 종료)는 기본값 AltF4로 남음.
    /// 이때 종료 코드는 종료를 미루는 쪽(ApiManagerBase·AutoRestartWatchdog)이 MarkQuitRequested로 정함. 자동 재시작 감시가
    /// 지켜보고 있고 ToggleFocusRestore 키(F)로 끄지 않았으면 감시가 다시 켜도록 0이 아닌 코드, 아니면 0임.
    /// 프로젝트 코드가 일부러 앱을 끌 때도 Set(reason)을 먼저 부를 것. 부르지 않고 Application.Quit()만 부르면 Alt+F4로 보고 감시가 다시 켬.
    /// </para>
    /// <para>
    /// 프로젝트가 직접 wantsToQuit에서 false를 돌려 종료를 취소(확인 창 등)한다면 그때 Clear()를 부를 것.
    /// 부르지 않으면 취소된 종료의 사유·종료 코드가 남아, 이후 Alt+F4로 끌 때 그 코드로 끝나고(예: 재시작 요청의 75면 감시가 다시 켬)
    /// IsQuitRequested가 true로 남아 AutoRestartWatchdog.TryRequestRestart가 거절됨.
    /// 취소하는 처리기는 ApiManagerBase보다 먼저 wantsToQuit에 등록하고 풀지 말 것(ApiManagerBase는 OnEnable에서 등록하므로
    /// RuntimeInitializeOnLoadMethod(AfterAssembliesLoaded)에서 등록. 루트 LifetimeScope가 BeforeSceneLoad에 만들어질 수 있어 그보다 이른 시점을 씀). 늦게 등록하면 ApiManagerBase가 종료 로그를 보낸 뒤(최대 ExitLogTimeoutSeconds 뒤)에야
    /// 불려 취소하게 되고, 이후 끌 때 종료 로그를 다시 보내지 않으며, 단발성 로그 대기열도 닫혀 idle·외부 API 로그를 보내지 않음.
    /// </para>
    /// </summary>
    public static class QuitReason
    {
        /// <summary>
        /// 사유를 기록하지 않은 종료(Alt+F4·창 닫기)의 기본 사유. 로그 메시지에 그대로 노출되는 값이라 표기 규칙(공백 포함)에 맞춤: "end (Alt + F4)".
        /// </summary>
        public const string AltF4 = "Alt + F4";

        public static string Current { get; private set; } = AltF4;

        /// <summary>
        /// 종료 로그를 보낸 뒤 다시 끝낼 때 Application.Quit에 넘길 종료 코드. 기본값 0.
        /// </summary>
        public static int ExitCode { get; private set; }

        /// <summary>
        /// 종료가 요청되어 진행 중이면 true. Set을 불렀거나 ApiManagerBase·AutoRestartWatchdog가 종료를 미룬 뒤부터 true이며,
        /// 이미 진행 중인 종료를 재시작 요청이 덮어쓰지 않게 하는 데 씀.
        /// </summary>
        public static bool IsQuitRequested { get; private set; }

        /// <summary>
        /// 종료 사유를 설정하여 이후 종료 로그에 반영되게 함. 일부러 끄는 경로이므로 종료 코드는 0으로 되돌림.
        /// </summary>
        public static void Set(string reason)
        {
            Set(reason, 0);
        }

        /// <summary>
        /// 종료 사유와 종료 코드를 함께 설정함. 이어서 Application.Quit(exitCode)를 부를 것.
        /// </summary>
        public static void Set(string reason, int exitCode)
        {
            Current = reason;
            ExitCode = exitCode;
            IsQuitRequested = true;
        }

        /// <summary>
        /// 종료가 취소됐을 때 사유·종료 코드·진행 중 표시를 기본값(AltF4, 0, false)으로 되돌림.
        /// </summary>
        public static void Clear()
        {
            Current = AltF4;
            ExitCode = 0;
            IsQuitRequested = false;
        }

        /// <summary>
        /// 사유를 기록하지 않은 종료(Alt+F4·창 닫기)를 진행 중으로 표시하고 그 종료 코드를 정함. 종료를 미루는 쪽이 부름.
        /// 이미 진행 중인 종료(Set을 불렀거나 먼저 표시함)는 사유와 종료 코드를 바꾸지 않음.
        /// </summary>
        internal static void MarkQuitRequested(int exitCode)
        {
            if (IsQuitRequested) return;

            IsQuitRequested = true;
            ExitCode = exitCode;
        }

        /// <summary>
        /// 도메인 리로드를 끈 에디터에서 이전 플레이의 종료 상태가 남지 않도록 플레이를 시작할 때 되돌림.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            Clear();
        }
    }
}
