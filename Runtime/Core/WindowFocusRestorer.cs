using System;
using System.Threading;
using Cysharp.Text;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.InputSystem;
using VContainer;
using VContainer.Unity;
using HuliacDev.Data;
using HuliacDev.UI;
using ZLogger;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace HuliacDev.Core
{
    /// <summary>
    /// 앱 창이 포커스를 잃으면 설정한 시간 뒤 창을 다시 앞으로 가져오는 서비스(Windows 스탠드얼론 빌드 전용).
    /// <para>
    /// Windows는 키보드 입력을 포커스가 있는 창에만 보내므로, 키보드처럼 입력하는 USB 바코드·QR 스캐너는
    /// 알림·업데이트 창·다른 프로그램이 포커스를 가져가면 누가 화면을 터치할 때까지 앱에 입력되지 않음.
    /// Input System의 Background Behavior로는 해결되지 않음(키보드 장치는 백그라운드 입력을 받지 못함).
    /// </para>
    /// <para>
    /// 앱 시작 시 켜져 있고, 운영자가 유지보수 중 다른 프로그램을 쓸 수 있도록 TemplateInputActions의
    /// System/ToggleFocusRestore(기본 F 키)로 끄고 켬. 토글하면 화면 위쪽에 바뀐 상태를 잠깐 보여 줌.
    /// Settings.json에서는 대기 시간·재시도 간격과 항상 위 사용 여부(alwaysOnTop)를 정함.
    /// 앱 종료 중에는 시도하지 않으며, 에디터와 다른 플랫폼에서는 아무것도 하지 않음.
    /// 언제 시도할지는 FocusRestoreSchedule이 정하고, 이 클래스는 포커스 이벤트·키 입력 연결과 user32 호출만 담당함.
    /// </para>
    /// <para>
    /// alwaysOnTop이 true면 앱 창을 항상 위(Topmost)로 두어, 나중에 뜬 다른 프로그램 창이 화면을 가리지 않게 함.
    /// Display.Activate로 연 보조 디스플레이 창도 같은 창 클래스라 함께 적용하며, 나중에 열린 창이나 풀린 상태를 잡도록
    /// 주기적으로 다시 확인함. ToggleFocusRestore 키로 끄면 항상 위도 함께 풀어, 점검할 때 작업 관리자·다른 프로그램을 볼 수 있게 함.
    /// </para>
    /// <para>
    /// 같은 키로 AutoRestartWatchdog의 Alt+F4 재시작도 함께 끄고 켬. 켜져 있으면 Alt+F4로 끈 앱을 감시가 다시 켜므로,
    /// 점검하려고 앱을 끌 때는 이 키로 먼저 끔. 토글 키가 있을 때만 Alt+F4 재시작을 켬(없으면 끌 방법이 없기 때문).
    /// </para>
    /// </summary>
    public class WindowFocusRestorer : IStartable, ITickable, IDisposable
    {
        /// <summary>
        /// 실제 포그라운드 창이 이 앱의 창인지 확인하고, 항상 위가 켜져 있으면 이 앱의 창이 모두 항상 위인지 다시 확인하는 간격(초).
        /// FocusRestoreSchedule의 최소 대기·재시도 간격(1초) 이하로 둘 것. 그래야 복구가 성공했는데 Unity가 포커스 이벤트를
        /// 보내지 않을 때도 다음 시도보다 먼저 확인해 대기를 끝냄.
        /// </summary>
        private const double PeriodicCheckIntervalSeconds = 1d;

        // 토글 표시에서 켜짐·꺼짐을 한눈에 구분하도록 상태 단어에 입히는 IMGUI 리치 텍스트 색(StatusMessageOverlay가 richText로 그림). 로그에는 넣지 않음.
        private const string OnColorTag = "<color=#5BD75B>";
        private const string OffColorTag = "<color=#FF5A5A>";
        private const string StartingColorTag = "<color=#FFD24A>";
        private const string ColorEndTag = "</color>";

        private readonly AppSettingsProvider _settingsProvider;
        private readonly ILogger<WindowFocusRestorer> _logger;
        private readonly TemplateInputActions _inputActions;

        private CancellationTokenSource _cts;
        private StatusMessageOverlay _statusOverlay;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private FocusRestoreSchedule _schedule;
        private IntPtr _windowHandle;
        private double _nextPeriodicCheckTime;
#endif

        private bool _isActive;
        private bool _isRestoreOn = true;
        private bool _useAlwaysOnTop;

        /// <summary>
        /// 설정 제공자와 로거를 주입받고, 토글 키에 쓸 TemplateInputActions를 조회함.
        /// TemplateInputActions는 ConfigureCoreComponents를 override한 프로젝트에서 빠질 수 있어
        /// 필수 의존성 대신 ResolveOrDefault로 조회함(없으면 토글 키 없이 켜진 채로 동작).
        /// </summary>
        public WindowFocusRestorer(AppSettingsProvider settingsProvider, ILogger<WindowFocusRestorer> logger,
            IObjectResolver resolver)
        {
            _settingsProvider = settingsProvider;
            _logger = logger;
            _inputActions = resolver.ResolveOrDefault<TemplateInputActions>();
        }

        /// <summary>
        /// VContainer 컨테이너 빌드 완료 시 자동 호출됨. 토글 키를 연결하고 앱 종료와 연결된 토큰으로 설정 로드를 시작함.
        /// </summary>
        public virtual void Start()
        {
            if (_inputActions != null)
            {
                _inputActions.System.ToggleFocusRestore.performed += OnToggleFocusRestore;
                // GameManagerBase가 입력 액션 전체를 켜기 전이거나 GameManagerBase가 없는 씬에서도 키가 동작하도록 이 액션만 켬.
                _inputActions.System.ToggleFocusRestore.Enable();
                // 끄는 키가 생겼으므로 Alt+F4 재시작을 포커스 복구와 같은 상태로 맞춤.
                AutoRestartWatchdog.SetAltF4Restart(this, _isRestoreOn);
            }
            else if (_logger != null)
            {
                _logger.ZLogWarning($"[WindowFocusRestorer] TemplateInputActions is not registered, so the ToggleFocusRestore key is unavailable. Focus restore stays on.");
            }

            _cts = CancellationTokenSource.CreateLinkedTokenSource(Application.exitCancellationToken);
            LoadSettingsAsync(_cts.Token).Forget();
        }

        /// <summary>
        /// Settings.json에서 대기 시간·재시도 간격과 항상 위 사용 여부를 읽어, Windows 스탠드얼론 빌드에서만 감시를 시작함.
        /// Settings.json을 읽지 못하면 AppSettingsProvider가 대체 설정을 돌려주므로 기본 타이밍으로, 항상 위 없이 동작함.
        /// </summary>
        protected virtual async UniTaskVoid LoadSettingsAsync(CancellationToken cancellationToken)
        {
            Settings settings;
            try
            {
                settings = await _settingsProvider.GetAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // 컨테이너 파기나 앱 종료로 정상 취소됨
                return;
            }

            // 토글 키의 상태 표시·로그가 항상 위도 함께 끄고 켠다고 알리도록 플랫폼과 상관없이 기억함(적용은 Windows 스탠드얼론 빌드만 함).
            _useAlwaysOnTop = settings != null && settings.alwaysOnTop;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Activate(settings ?? new Settings());
#else
            if (_logger != null) _logger.ZLogInformation($"[WindowFocusRestorer] Focus restore only runs in Windows standalone builds. Skipped on this platform.");
#endif
        }

        /// <summary>
        /// 운영자 키 입력으로 포커스 복구(항상 위를 켰으면 항상 위도 함께)와 Alt+F4 재시작을 끄거나 켜고, 바뀐 상태를 화면에 잠깐 보여 줌.
        /// 글자 입력 칸에 적는 중이면 그 글자로 보고 무시함.
        /// </summary>
        protected virtual void OnToggleFocusRestore(InputAction.CallbackContext _)
        {
            if (TextInputFocus.IsTyping) return;

            _isRestoreOn = !_isRestoreOn;
            AutoRestartWatchdog.SetAltF4Restart(this, _isRestoreOn);

            // 감시 상태는 OS에 물으므로 한 번만 읽어 기능 이름과 감시 상태 줄에 함께 씀.
            AutoRestartWatchdog.WatchStatus watchStatus = AutoRestartWatchdog.CurrentWatchStatus;
            string featureName = BuildToggleFeatureName(_useAlwaysOnTop, watchStatus != AutoRestartWatchdog.WatchStatus.Off, out bool isPlural);
            string watchdogLine = BuildWatchdogStatusLine(watchStatus, AutoRestartWatchdog.IsAltF4RestartOn, AutoRestartWatchdog.IsHangRestartOn);

            if (_logger != null)
            {
                _logger.ZLogInformation($"[WindowFocusRestorer] {featureName} turned {(_isRestoreOn ? "on" : "off")} by the ToggleFocusRestore key. {watchdogLine}");
            }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // 끌 때는 그 자리에서 풀어 다른 프로그램 창이 앱 위로 올라올 수 있게 하고, 켤 때는 다음 Tick에서 바로 다시 적용함.
            if (_isActive && _useAlwaysOnTop)
            {
                if (_isRestoreOn)
                {
                    _nextPeriodicCheckTime = 0d;
                }
                else
                {
                    SetAlwaysOnTop(false);
                }
            }
#endif

            ShowToggleStatus(featureName, isPlural,
                BuildWatchdogStatusLine(watchStatus, AutoRestartWatchdog.IsAltF4RestartOn, AutoRestartWatchdog.IsHangRestartOn, true));
        }

        /// <summary>
        /// 토글 키가 끄고 켜는 기능의 표시 이름을 고름. 항상 위는 켰을 때만, Alt+F4 재시작은 감시가 지켜보고 있거나 지켜보기 시작하는 중일 때만 넣음
        /// (감시가 없으면 Alt+F4로 꺼도 다시 켜지지 않으므로). 기능이 둘 이상이면 isPlural이 true임. 문자열을 새로 만들지 않도록 상수를 돌려줌.
        /// </summary>
        internal static string BuildToggleFeatureName(bool useAlwaysOnTop, bool includeAltF4Restart, out bool isPlural)
        {
            isPlural = useAlwaysOnTop || includeAltF4Restart;

            if (useAlwaysOnTop && includeAltF4Restart) return "Focus restore, always on top and Alt+F4 restart";
            if (useAlwaysOnTop) return "Focus restore and always on top";
            if (includeAltF4Restart) return "Focus restore and Alt+F4 restart";
            return "Focus restore";
        }

        /// <summary>
        /// 토글 표시 둘째 줄에 쓸 자동 재시작 감시 상태를 만듦. 토글 키로 꺼도 크래시·응답 없음 재시작은 남는다는 것을 알려,
        /// 점검 중 감시가 모두 꺼졌다고 오해하지 않게 함. 감시가 무엇을 다시 켜는지는 Alt+F4 재시작과 응답 없음 감지가 켜져 있는지에 따라 적음.
        /// 감시가 뜨는 중에는 Alt+F4를 다시 켜지 않고, 크래시도 감시가 앱을 잡기 전이면 다시 켜지 않을 수 있으므로 무엇을 다시 켜는지 적지 않음.
        /// useColor가 true면 화면 표시용으로 상태 단어에 색(지켜보는 중 초록, 뜨는 중 노랑, 꺼짐 빨강)을 입힘. 로그에는 false로 씀.
        /// </summary>
        internal static string BuildWatchdogStatusLine(AutoRestartWatchdog.WatchStatus status, bool isAltF4RestartOn, bool isHangRestartOn, bool useColor = false)
        {
            if (status == AutoRestartWatchdog.WatchStatus.Off)
            {
                return ZString.Concat("Watchdog: ", Colorize("off", OffColorTag, useColor), " (disabled, Editor or not running - see AutoRestart.log)");
            }

            if (status == AutoRestartWatchdog.WatchStatus.Starting)
            {
                return ZString.Concat("Watchdog: ", Colorize("starting", StartingColorTag, useColor), " (restarts apply once it is watching)");
            }

            string restarts;
            if (isAltF4RestartOn)
            {
                restarts = isHangRestartOn ? " (restarts after crash, hang or Alt+F4)" : " (restarts after crash or Alt+F4)";
            }
            else
            {
                restarts = isHangRestartOn ? " (still restarts after crash or hang)" : " (still restarts after crash)";
            }

            return ZString.Concat("Watchdog: ", Colorize("watching", OnColorTag, useColor), restarts);
        }

        /// <summary>useColor가 true면 단어를 색 태그로 감싸고, 아니면 그대로 돌려줌.</summary>
        private static string Colorize(string word, string colorTag, bool useColor)
        {
            return useColor ? ZString.Concat(colorTag, word, ColorEndTag) : word;
        }

        /// <summary>
        /// 토글 키가 끄고 켜는 기능의 켜짐·꺼짐을 화면 위쪽에 잠깐 표시하고, 둘째 줄에 자동 재시작 감시 상태를 보여 줌. 상태가 로그에만 남으면
        /// 유지보수 중 꺼 둔 채 잊기 쉬워, 끌 때는 다시 켜는 키도 함께 보여 줌. 키 이름은 ConfigureInputBindings로 바꾼 바인딩을 그대로 따름.
        /// </summary>
        protected virtual void ShowToggleStatus(string featureName, bool isPlural, string watchdogLine)
        {
            if (!_statusOverlay)
            {
                _statusOverlay = StatusMessageOverlay.Create("FocusRestoreStatusOverlay");
            }

            if (_isRestoreOn)
            {
                _statusOverlay.Show(ZString.Concat(featureName, " ", OnColorTag, "ON", ColorEndTag, "\n", watchdogLine));
            }
            else
            {
                string keyName = _inputActions.System.ToggleFocusRestore.GetBindingDisplayString();
                string pronoun = isPlural ? "them" : "it";
                _statusOverlay.Show(ZString.Concat(featureName, " ", OffColorTag, "OFF", ColorEndTag, " - press ", keyName, " to turn ", pronoun, " back on\n", watchdogLine));
            }
        }

        /// <summary>
        /// 다음 시도 시각이 되면 창을 앞으로 가져오도록 시도하고, 항상 위를 켰으면 주기적으로 다시 적용함.
        /// 키로 꺼져 있거나 앱 종료가 시작됐으면 둘 다 하지 않음.
        /// </summary>
        public virtual void Tick()
        {
            if (!_isActive || !_isRestoreOn || _cts == null || _cts.IsCancellationRequested) return;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            double now = Time.realtimeSinceStartupAsDouble;

            if (now >= _nextPeriodicCheckTime)
            {
                _nextPeriodicCheckTime = now + PeriodicCheckIntervalSeconds;

                // Unity의 포커스 상태(Application.isFocused)는 Windows가 앞으로 내보내지 않은 창에서도 true일 수 있음. 감시가 다시 켠 앱처럼
                // 뒤에서 실행된 프로그램은 화면에 보여도(항상 위면 맨 위에 그려져도) 키보드 입력은 다른 창으로 감. 그래서 실제 포그라운드 창이
                // 이 앱의 것인지 확인해, 아니면 포커스를 잃은 것처럼 되찾고 돌아왔으면 대기를 끝냄. 다음 시도보다 먼저 확인해야 이미 돌아온 창에 다시 시도하지 않음.
                CheckForeground(now);

                // Display.Activate로 나중에 열린 보조 디스플레이 창과, 어떤 이유로든 풀린 항상 위(보조 창을 열면 메인 창도 풀림)를 다시 잡음.
                if (_useAlwaysOnTop)
                {
                    SetAlwaysOnTop(true);
                }
            }

            if (_schedule.TryBeginAttempt(now))
            {
                TryRestoreFocus();
            }
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        /// <summary>
        /// 설정 값으로 시도 일정을 만들고 포커스 변경 이벤트 구독을 시작함.
        /// 시작 시점에 이미 포커스가 없으면(예: 부팅 직후 다른 창이 앞에 있음) 곧바로 대기를 시작함.
        /// </summary>
        protected virtual void Activate(Settings settings)
        {
            _schedule = new FocusRestoreSchedule(settings.focusRestoreDelay, settings.focusRestoreRetryInterval);

            if (!Application.runInBackground && _logger != null)
            {
                _logger.ZLogWarning($"[WindowFocusRestorer] Run In Background is off. The player pauses while unfocused, so focus restore cannot run until focus returns. Turn on Player Settings > Run In Background.");
            }

            if (Application.isFocused)
            {
                RememberActiveWindow();
            }
            else
            {
                _schedule.OnFocusLost(Time.realtimeSinceStartupAsDouble);
            }

            Application.focusChanged += OnFocusChanged;
            _isActive = true;

            // 포그라운드 확인은 한 간격 뒤부터 함. 막 켜진 창을 Windows가 아직 활성화하지 않은 첫 프레임에 확인하면, 평소처럼 켠 앱도
            // 다른 창이 앞에 있다고 보고 로그를 남기기 때문. 항상 위는 기다릴 이유가 없으므로 바로 적용함.
            _nextPeriodicCheckTime = Time.realtimeSinceStartupAsDouble + PeriodicCheckIntervalSeconds;
            if (_isRestoreOn && _useAlwaysOnTop)
            {
                SetAlwaysOnTop(true);
            }

            if (_logger != null)
            {
                _logger.ZLogInformation($"[WindowFocusRestorer] Started ({(_isRestoreOn ? "on" : "off")}). Brings the window back {_schedule.DelaySeconds}s after focus is lost and retries every {_schedule.RetryIntervalSeconds}s. Always on top is {(_useAlwaysOnTop ? "enabled" : "disabled")} (alwaysOnTop).");

                // 토글 키가 없으면 점검할 때 항상 위를 끌 방법이 없어 작업 관리자·오류 창이 계속 가려지므로 미리 알림.
                if (_useAlwaysOnTop && _inputActions == null)
                {
                    _logger.ZLogWarning($"[WindowFocusRestorer] Always on top is enabled but the ToggleFocusRestore key is unavailable, so it cannot be turned off for maintenance. Close the app with Alt+F4 instead.");
                }
            }
        }

        /// <summary>
        /// 포커스를 잃으면 대기를 시작하고, 돌아오면 시도를 멈추고 창 핸들을 다시 기억함.
        /// Unity가 포커스를 얻었다고 알려도 실제 포그라운드 창이 이 앱의 것이 아니면(복구 시도가 거부된 경우 등) 기다리기를 계속함.
        /// 대기를 끝냈다가 CheckForeground가 곧바로 다시 시작하면 실패 경고·로그가 되풀이되기 때문.
        /// </summary>
        protected virtual void OnFocusChanged(bool hasFocus)
        {
            if (hasFocus)
            {
                if (NativeMethods.IsOwnProcessWindow(NativeMethods.GetForegroundWindow())) MarkFocusReturned();
                return;
            }

            if (_schedule.IsWaitingForFocus) return;

            _schedule.OnFocusLost(Time.realtimeSinceStartupAsDouble);

            if (_logger == null) return;

            // 키로 꺼 둔 상태에서는 Tick이 시도하지 않으므로, 되돌아온다는 로그를 남기면 로그만 보고 원인을 찾을 수 없음.
            if (_isRestoreOn)
            {
                _logger.ZLogInformation($"[WindowFocusRestorer] Focus lost. Will bring the window back in {_schedule.DelaySeconds}s.");
            }
            else
            {
                _logger.ZLogInformation($"[WindowFocusRestorer] Focus lost. Focus restore is off (ToggleFocusRestore key), so the window will not be brought back.");
            }
        }

        /// <summary>
        /// 실제 포그라운드 창을 확인함. 되찾을 창(ResolveOwnWindow)이면서 기다리는 중이면 대기를 끝내고(Unity가 포커스를 되찾았다고 알리지 않는 경우),
        /// 다른 프로그램의 창이거나 포그라운드 창이 없으면서 아직 기다리는 중이 아니면 대기를 시작함(Unity는 포커스가 있다고 보는 경우).
        /// 보조 디스플레이 창 등 이 앱의 다른 창이 앞에 있으면 아무것도 하지 않고 Unity의 포커스 이벤트에 맡김. 키 입력이 그 창으로
        /// 들어가는지 여기서는 알 수 없어, 이 확인을 넣기 전과 같게 둠(Unity가 포커스를 잃었다고 알리면 대기 시간 뒤 되찾을 창을 앞으로 가져옴).
        /// </summary>
        protected virtual void CheckForeground(double now)
        {
            IntPtr foregroundWindow = NativeMethods.GetForegroundWindow();
            if (foregroundWindow != IntPtr.Zero && foregroundWindow == ResolveOwnWindow())
            {
                if (_schedule.IsWaitingForFocus) MarkFocusReturned();
                return;
            }

            if (NativeMethods.IsOwnProcessWindow(foregroundWindow) || _schedule.IsWaitingForFocus) return;

            _schedule.OnFocusLost(now);
            if (_logger != null)
            {
                _logger.ZLogInformation($"[WindowFocusRestorer] Another window is in the foreground, so keyboard input does not reach this app (also happens when Windows does not activate an app started in the background, such as a watchdog restart). Will bring it back in {_schedule.DelaySeconds}s.");
            }
        }

        /// <summary>
        /// 포커스가 돌아왔음을 기록하고 창 핸들을 다시 기억함. 되찾으려고 시도했던 경우에만 몇 번 만에 돌아왔는지 남김.
        /// </summary>
        protected virtual void MarkFocusReturned()
        {
            RememberActiveWindow();

            if (_schedule.OnFocusGained() && _schedule.AttemptCount > 0 && _logger != null)
            {
                _logger.ZLogInformation($"[WindowFocusRestorer] Focus returned after {_schedule.AttemptCount} restore attempt(s).");
            }
        }

        /// <summary>
        /// 앱 창을 앞으로 가져오도록 한 번 시도하고, 이번 포커스 이탈에서 처음 실패했을 때만 경고를 남김.
        /// </summary>
        protected virtual void TryRestoreFocus()
        {
            IntPtr windowHandle = ResolveOwnWindow();
            bool succeeded = windowHandle != IntPtr.Zero && NativeMethods.BringToForeground(windowHandle);

            if (succeeded || !_schedule.RecordFailure() || _logger == null) return;

            if (windowHandle == IntPtr.Zero)
            {
                _logger.ZLogWarning($"[WindowFocusRestorer] Could not find this app's window. Will keep retrying every {_schedule.RetryIntervalSeconds}s.");
            }
            else
            {
                _logger.ZLogWarning($"[WindowFocusRestorer] Windows did not bring the window to the foreground (attempt {_schedule.AttemptCount}). The foreground lock, the lock screen, or an elevated window in front can block it. Will keep retrying every {_schedule.RetryIntervalSeconds}s.");
            }
        }

        /// <summary>
        /// 이 앱의 창을 모두 항상 위로 두거나 풀고, 상태가 바뀐 창이 있을 때만 로그를 남김.
        /// 이미 항상 위인 창은 건드리지 않으므로, 나중에 항상 위로 뜬 다른 창(화상 키보드 등)과 순서를 다투지 않음.
        /// </summary>
        protected virtual void SetAlwaysOnTop(bool isOnTop)
        {
            int changedCount = NativeMethods.SetOwnWindowsTopmost(isOnTop);
            if (changedCount == 0 || _logger == null) return;

            _logger.ZLogInformation($"[WindowFocusRestorer] Always on top {(isOnTop ? "applied to" : "removed from")} {changedCount} window(s).");
        }

        /// <summary>
        /// 포커스가 있을 때 현재 스레드의 활성 창(이 앱의 창)을 기억함.
        /// </summary>
        protected virtual void RememberActiveWindow()
        {
            IntPtr activeWindow = NativeMethods.GetActiveWindow();
            if (activeWindow != IntPtr.Zero)
            {
                _windowHandle = activeWindow;
            }
        }

        /// <summary>
        /// 기억한 창 핸들이 유효하면 그대로 쓰고, 없거나 무효하면 이 프로세스의 Unity 창을 찾아 기억함.
        /// 앱이 한 번도 포커스를 얻지 못한 채 시작된 경우를 위한 대체 경로임.
        /// </summary>
        protected virtual IntPtr ResolveOwnWindow()
        {
            if (_windowHandle != IntPtr.Zero && NativeMethods.IsWindow(_windowHandle))
            {
                return _windowHandle;
            }

            _windowHandle = NativeMethods.FindOwnUnityWindow();
            return _windowHandle;
        }

        /// <summary>
        /// 창을 앞으로 가져오고 항상 위로 두는 데 쓰는 user32·kernel32 호출 모음.
        /// </summary>
        private static class NativeMethods
        {
            /// <summary>Unity 스탠드얼론 플레이어 창의 클래스 이름. Display.Activate로 연 보조 디스플레이 창도 같은 클래스를 씀.</summary>
            private const string UnityWindowClassName = "UnityWndClass";

            private const int SwRestore = 9;

            /// <summary>Unity가 지원하는 최대 디스플레이 수. 이 프로세스의 Unity 창은 이보다 많지 않음.</summary>
            private const int MaxOwnWindowCount = 8;

            private const int GwlExStyle = -20;
            private const int WsExTopmost = 0x00000008;
            private const uint SwpNoSize = 0x0001;
            private const uint SwpNoMove = 0x0002;
            private const uint SwpNoActivate = 0x0010;

            /// <summary>CollectOwnUnityWindows가 호출마다 배열을 만들지 않도록 재사용하는 버퍼(메인 스레드에서만 씀).</summary>
            private static readonly IntPtr[] OwnWindowBuffer = new IntPtr[MaxOwnWindowCount];

            private static readonly IntPtr HwndTopmost = new IntPtr(-1);
            private static readonly IntPtr HwndNoTopmost = new IntPtr(-2);

            /// <summary>이 스레드의 활성 창 핸들을 돌려줌.</summary>
            [DllImport("user32.dll")]
            public static extern IntPtr GetActiveWindow();

            /// <summary>핸들이 아직 살아 있는 창인지 확인함.</summary>
            [DllImport("user32.dll")]
            public static extern bool IsWindow(IntPtr hWnd);

            /// <summary>지금 포그라운드인 창(키보드 입력을 받는 창) 핸들을 돌려줌. 잠금 화면·창 전환 중에는 IntPtr.Zero일 수 있음.</summary>
            [DllImport("user32.dll")]
            public static extern IntPtr GetForegroundWindow();

            /// <summary>창을 포그라운드로 가져오고 성공 여부를 돌려줌.</summary>
            [DllImport("user32.dll")]
            private static extern bool SetForegroundWindow(IntPtr hWnd);

            /// <summary>창을 Z 순서 맨 위로 올림.</summary>
            [DllImport("user32.dll")]
            private static extern bool BringWindowToTop(IntPtr hWnd);

            /// <summary>창의 표시 상태(복원 등)를 바꿈.</summary>
            [DllImport("user32.dll")]
            private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

            /// <summary>창이 최소화돼 있는지 확인함.</summary>
            [DllImport("user32.dll")]
            private static extern bool IsIconic(IntPtr hWnd);

            /// <summary>두 스레드의 입력 상태를 붙이거나 뗌.</summary>
            [DllImport("user32.dll")]
            private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

            /// <summary>창이 Windows에 응답 없음으로 판정됐는지 확인함.</summary>
            [DllImport("user32.dll")]
            private static extern bool IsHungAppWindow(IntPtr hWnd);

            /// <summary>창을 만든 스레드와 프로세스 ID를 돌려줌.</summary>
            [DllImport("user32.dll")]
            private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

            /// <summary>클래스 이름으로 다음 최상위 창을 찾음.</summary>
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string lpszClass, string lpszWindow);

            /// <summary>창의 Z 순서(항상 위 여부)를 바꿈.</summary>
            [DllImport("user32.dll")]
            private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

            /// <summary>창의 확장 스타일(항상 위 여부 포함)을 읽음.</summary>
            // 확장 스타일(32비트 값)만 읽으므로 64비트에서도 GetWindowLongPtr가 필요 없음. A/W 접미사 탐색에 기대지 않도록 이름을 직접 지정함.
            [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
            private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

            /// <summary>지금 스레드의 ID를 돌려줌.</summary>
            [DllImport("kernel32.dll")]
            private static extern uint GetCurrentThreadId();

            /// <summary>이 프로세스의 ID를 돌려줌.</summary>
            [DllImport("kernel32.dll")]
            private static extern uint GetCurrentProcessId();

            /// <summary>
            /// 창을 포그라운드로 가져오고 성공 여부를 돌려줌.
            /// 포그라운드 잠금 때문에 SetForegroundWindow만으로는 거부되는 경우가 많아, 현재 포그라운드 창의
            /// 스레드에 입력 상태를 잠시 붙인 채 호출하고 바로 분리함. 단 포그라운드 창이 응답 없음(멈춤) 상태면 붙이지 않음.
            /// 최소화된 경우에만 SW_RESTORE를 써서, 최소화되지 않은 창의 크기·상태는 건드리지 않음.
            /// </summary>
            public static bool BringToForeground(IntPtr windowHandle)
            {
                IntPtr foregroundWindow = GetForegroundWindow();
                if (foregroundWindow == windowHandle) return true;

                uint currentThreadId = GetCurrentThreadId();
                uint foregroundThreadId = foregroundWindow != IntPtr.Zero
                    ? GetWindowThreadProcessId(foregroundWindow, out uint _)
                    : 0;

                // 입력을 붙이면 두 스레드가 입력 상태를 공유해, 상대 스레드가 멈춰 있으면 이 앱의 메인 스레드도 입력 처리에서
                // 함께 멈출 수 있음. 응답 없는 창이면 붙이지 않고 시도만 하며, 거부되면 다음 재시도 때 다시 확인함.
                bool canAttach = foregroundThreadId != 0 && foregroundThreadId != currentThreadId
                    && !IsHungAppWindow(foregroundWindow);
                bool isAttached = canAttach && AttachThreadInput(currentThreadId, foregroundThreadId, true);

                try
                {
                    if (IsIconic(windowHandle))
                    {
                        ShowWindow(windowHandle, SwRestore);
                    }

                    BringWindowToTop(windowHandle);
                    SetForegroundWindow(windowHandle);
                }
                finally
                {
                    if (isAttached)
                    {
                        AttachThreadInput(currentThreadId, foregroundThreadId, false);
                    }
                }

                return GetForegroundWindow() == windowHandle;
            }

            /// <summary>
            /// 창이 이 프로세스의 것이면 true. 보조 디스플레이 창 등 이 프로세스의 다른 창도 포함하며, 핸들이 없으면 false.
            /// </summary>
            public static bool IsOwnProcessWindow(IntPtr window)
            {
                if (window == IntPtr.Zero) return false;

                GetWindowThreadProcessId(window, out uint processId);
                return processId == GetCurrentProcessId();
            }

            /// <summary>
            /// 이 프로세스가 만든 Unity 플레이어 창을 찾음. 같은 PC에서 도는 다른 Unity 앱의 창은 프로세스 ID로 걸러냄.
            /// </summary>
            public static IntPtr FindOwnUnityWindow()
            {
                return CollectOwnUnityWindows() > 0 ? OwnWindowBuffer[0] : IntPtr.Zero;
            }

            /// <summary>
            /// 이 프로세스의 Unity 창(보조 디스플레이 창 포함)을 모두 찾아, 항상 위 상태가 원하는 값과 다른 창만 바꾸고
            /// 바꾼 창 수를 돌려줌. 위치·크기·활성 상태는 건드리지 않음.
            /// </summary>
            public static int SetOwnWindowsTopmost(bool isTopmost)
            {
                IntPtr insertAfter = isTopmost ? HwndTopmost : HwndNoTopmost;
                int windowCount = CollectOwnUnityWindows();
                int changedCount = 0;

                for (int i = 0; i < windowCount; i++)
                {
                    IntPtr window = OwnWindowBuffer[i];
                    bool isCurrentlyTopmost = (GetWindowLong(window, GwlExStyle) & WsExTopmost) != 0;
                    if (isCurrentlyTopmost == isTopmost) continue;

                    if (SetWindowPos(window, insertAfter, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate))
                    {
                        changedCount++;
                    }
                }

                return changedCount;
            }

            /// <summary>
            /// 이 프로세스의 Unity 창을 위에서부터 z-order 순서로 OwnWindowBuffer에 모으고 개수를 돌려줌.
            /// 같은 PC에서 도는 다른 Unity 앱의 창은 프로세스 ID로 걸러냄. FindWindowEx는 넘긴 창 다음 z-order부터 찾으므로,
            /// 찾는 도중 창을 옮기면 이미 지난 위치로 간 다른 창을 건너뛰게 됨. 그래서 창을 바꾸는 쪽은 먼저 목록을 다 모음.
            /// </summary>
            private static int CollectOwnUnityWindows()
            {
                uint currentProcessId = GetCurrentProcessId();
                IntPtr candidate = IntPtr.Zero;
                int count = 0;

                while (count < OwnWindowBuffer.Length
                    && (candidate = FindWindowEx(IntPtr.Zero, candidate, UnityWindowClassName, null)) != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(candidate, out uint processId);
                    if (processId == currentProcessId)
                    {
                        OwnWindowBuffer[count++] = candidate;
                    }
                }

                return count;
            }
        }
#endif

        /// <summary>
        /// 컨테이너 파기 시 VContainer가 자동 호출함. 포커스 이벤트·키 입력 구독과 설정 로드, 상태 표시 오버레이를 정리하고,
        /// 이 서비스가 켠 항상 위를 풂.
        /// </summary>
        public virtual void Dispose()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Application.focusChanged -= OnFocusChanged;

            // 앱은 계속 도는데 컨테이너만 파기되면 끄는 키도 함께 사라지므로, 항상 위가 남지 않게 풂.
            if (_isActive && _useAlwaysOnTop)
            {
                NativeMethods.SetOwnWindowsTopmost(false);
            }
#endif
            if (_inputActions != null)
            {
                _inputActions.System.ToggleFocusRestore.performed -= OnToggleFocusRestore;
                // 끄는 키가 사라지므로, Alt+F4로 끈 앱이 계속 다시 켜지지 않게 Alt+F4 재시작도 끔(그사이 다른 스코프가 정했으면 그대로 둠).
                AutoRestartWatchdog.ReleaseAltF4Restart(this);
            }

            // 오버레이는 씬을 넘어 유지되도록 만들었으므로, 이 서비스가 사라질 때 함께 파괴해야 남지 않음.
            if (_statusOverlay)
            {
                UnityEngine.Object.Destroy(_statusOverlay.gameObject);
                _statusOverlay = null;
            }

            _isActive = false;

            if (_cts == null) return;

            _cts.Cancel();
            _cts.Dispose();
            _cts = null;
        }
    }
}
