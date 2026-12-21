using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Text;
using Cysharp.Threading.Tasks;
using MessagePipe;
using Microsoft.Extensions.Logging;
using UnityEngine;
using VContainer;
using HuliacDev.App;
using HuliacDev.Core;
using HuliacDev.Data;
using HuliacDev.Utils;
using ZLogger;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace HuliacDev.Network
{
    /// <summary>
    /// 프로그램 시작·종료·idle 화면 진입 로그를 서버에 전송하는 매니저의 기반 클래스.
    /// 콘텐츠마다 호출해야 하는 API가 다를 수 있으므로, 프로젝트별 클래스가 이 클래스를
    /// 상속해 Start()를 override하고 <see cref="ApiRetryUtil.SendGetRequestWithRetryAsync"/>를
    /// 재사용하면 여기서 다루는 로그 외의 다른 API 호출에도 동일한 재시도/네트워크 확인/
    /// 에디터·디벨롭 빌드 스킵 정책을 그대로 적용할 수 있음(GameManagerBase와 동일하게,
    /// abstract이므로 씬에는 이 클래스를 상속한 프로젝트 전용 클래스를 배치할 것).
    /// <para>
    /// Settings.json의 apiUrl은 idx_content_device, uid 등 콘텐츠별 쿼리 파라미터가
    /// 이미 포함된 형태(message= 까지)로 서버에서 발급되므로, 각 로그는 여기에 상태
    /// 메시지 값만 이어붙여 GET 요청을 보냄. 메시지 규칙: 시작 "start"(그날 처음)/"start (user restart)"(같은 날 다시 켬)/
    /// "start (auto restart)"(자동 재시작 감시가 다시 켬), 종료 "end (Alt + F4)"/
    /// "end ({QuitReason.Set이나 TryRequestRestart의 reason})", idle 진입 "move_idle"/
    /// "move_idle_timeout", 외부 API 호출 "Call API {url}", 외부 API 응답 "Return OK"/
    /// "Return fail"(실패 사유를 알 수 있으면 "Return fail: {reason}").
    /// </para>
    /// <para>
    /// idle·외부 API 로그 같은 단발성 로그(<see cref="SendMoveIdleLogAsync"/> 등)는 인스턴스마다 하나인 대기열에 넣고 바로 돌아오므로,
    /// await 해도 전송이 끝났다는 뜻이 아님. 전송 루프 하나가 넣은 순서대로 하나씩 보내므로 서버에 도착하는 순서는 호출 순서와 같음.
    /// 서버가 실패하는 동안에는 앞 로그의 재시도가 끝나야 다음 로그를 보내므로 늦게 도착할 수 있음(서버가 받은 시각이 실제보다 늦어짐).
    /// 기다리는 로그가 <see cref="MaxPendingLogCount"/>개를 넘으면 가장 오래된 것부터 버리고, 종료 로그를 보내기 시작하거나 파괴되면
    /// 남은 로그를 버리고 보내는 중인 로그도 취소함. 시작·종료 로그는 대기열을 거치지 않음.
    /// </para>
    /// </summary>
    public abstract class ApiManagerBase : MonoBehaviour
    {
        /// <summary>
        /// 오늘 시작 로그를 이미 성공적으로 전송했는지 판별하기 위해 마지막 전송 날짜를
        /// 기기에 저장해두는 PlayerPrefs 키. 같은 날 재실행되면 "재시작"으로 구분함.
        /// </summary>
        private const string LastStartupLogDateKey = "ApiManagerBase_LastStartupLogDate";

        /// <summary>
        /// 정상 종료 시 서버에 보낼 상태 메시지. 실제 전송 시에는 QuitReason.Current를 덧붙여
        /// "end (Alt + F4)"·"end (Monitor Reconnect)" 형태로 나감(BuildExitMessage).
        /// </summary>
        private const string ExitLogMessage = "end";

        private const string StartupMessage = "start";
        private const string UserRestartStartupMessage = "start (user restart)";
        private const string AutoRestartStartupMessage = "start (auto restart)";

        private const string MoveIdleMessage = "move_idle";
        private const string MoveIdleTimeoutMessage = "move_idle_timeout";
        private const string ExternalApiCallPrefix = "Call API ";
        private const string ExternalApiReturnOkMessage = "Return OK";
        private const string ExternalApiReturnFailMessage = "Return fail";

        /// <summary>
        /// 예외 메시지를 실패 사유로 자동 전송하기 전에 URL 쿼리 스트링(?뒤)을 제거하기 위한 패턴.
        /// 실패한 요청의 URL이 예외 메시지에 그대로 포함되는 경우가 있는데, 쿼리 스트링에는 API 키·
        /// 토큰 등이 담기는 경우가 많아 그대로 사내 로그 서버로 전송하면 유출될 수 있음(SanitizeFailReason 참고).
        /// </summary>
        private static readonly Regex FailReasonQueryStringPattern = new Regex(@"\?[^\s""')]*", RegexOptions.Compiled);

        private ISubscriber<InactivityTimeoutEvent> _inactivityTimeoutSubscriber;
        private IDisposable _inactivityTimeoutSubscription;

        private ISubscriber<MoveIdleEvent> _moveIdleSubscriber;
        private IDisposable _moveIdleSubscription;

        private ISubscriber<ExternalApiCallEvent> _externalApiCallSubscriber;
        private IDisposable _externalApiCallSubscription;

        private ISubscriber<ExternalApiReturnEvent> _externalApiReturnSubscriber;
        private IDisposable _externalApiReturnSubscription;

        // 단발성 로그 대기열. 다른 스레드에서도 넣을 수 있어 이 객체로 잠그고, 꺼내 보내는 것은 메인 스레드의 전송 루프 하나가 함.
        private readonly Queue<PendingLog> _pendingLogs = new Queue<PendingLog>();

        // 전송 루프가 보내는 중인 로그를 취소하는 CTS. 파괴될 때와 종료 로그를 보내기 시작할 때 취소함. 메인 스레드에서만 씀.
        private CancellationTokenSource _pendingLogsCts;

        // 대기열이 로그 한 건을 보낼 때 부르는 처리. 기본은 SendSimpleLogAsync이고 테스트만 바꿈.
        private Func<string, CancellationToken, UniTask> _sendPendingLog;

        private bool _isOriginal;

        // 종료 요청을 한 번 보류하고 로그를 보낸 뒤 다시 종료를 진행하기 위한 상태.
        private bool _isQuitConfirmed;
        private bool _isSendingExitLog;

        // 전송 루프가 돌고 있는지와, 파괴·종료 중이라 더는 로그를 받지 않는지. _pendingLogs 잠금 안에서만 읽고 바꿈.
        private bool _isSendingPendingLogs;
        private bool _isPendingLogQueueClosed;

        protected ILogger<ApiManagerBase> Logger { get; private set; }
        protected AppSettingsProvider SettingsProvider { get; private set; }

        /// <summary>
        /// 종료 로그의 최대 시도 횟수. 시작 로그와 달리 사용자가 종료를 기다리는 상황이고,
        /// OS가 앱 종료를 기다려주는 시간(WaitToKillAppTimeout)도 제한적이므로 짧게 잡음.
        /// </summary>
        protected virtual int ExitLogMaxAttemptCount => 3;

        /// <summary>종료 로그 재시도 사이의 대기 시간(초).</summary>
        protected virtual float ExitLogRetryDelaySeconds => 1f;

        /// <summary>
        /// 종료 로그 전송 전체에 허용하는 최대 시간(초). 이 시간을 넘기면 전송을 포기하고
        /// 종료를 진행함. 로그 때문에 종료가 무한정 막히는 것을 막기 위함.
        /// </summary>
        protected virtual float ExitLogTimeoutSeconds => 5f;

        /// <summary>
        /// 시작 로그로 판정을 보정하지 못한 채 Windows 판정 때문에 로그가 막혀 있을 때, 로그 하나를 거르지 않고 보내
        /// 서버에 닿는지 다시 확인하는 최소 간격(초). 인터넷이 정말 없으면 확인할 때마다 실패 로그가 남으므로 너무 짧게 잡지 않음.
        /// </summary>
        protected virtual float InternetProbeIntervalSeconds => 300f;

        /// <summary>
        /// 전송을 기다리는 단발성 로그의 최대 개수(보내는 중인 로그는 세지 않음). 서버가 오래 실패하는 동안 대기열이 끝없이 쌓이지 않게 하며,
        /// 넘으면 가장 오래된 로그부터 버림(남은 로그가 최근 상황이므로). 로그 한 건은 짧은 문자열이라 기본 100개도 메모리 부담은 작음.
        /// </summary>
        protected virtual int MaxPendingLogCount => 100;

        /// <summary>
        /// VContainer 의존성 주입. 로거, 설정 제공자 및 이벤트 구독자를 할당함.
        /// </summary>
        [Inject]
        public virtual void Construct(ILogger<ApiManagerBase> logger, AppSettingsProvider settingsProvider,
            ISubscriber<InactivityTimeoutEvent> inactivityTimeoutSubscriber, ISubscriber<MoveIdleEvent> moveIdleSubscriber,
            IObjectResolver resolver)
        {
            Logger = logger;
            SettingsProvider = settingsProvider;
            _inactivityTimeoutSubscriber = inactivityTimeoutSubscriber;
            _moveIdleSubscriber = moveIdleSubscriber;

            // 외부 API 이벤트 브로커는 ConfigureMessagePipe를 override한 프로젝트에서 빠질 수 있는
            // 선택적 의존성이므로 ResolveOrDefault로 조회한다. 매개변수 기본값(= null)은 이 VContainer
            // 버전이 주입 시 참조하지 않아, 미등록 시 null이 들어오는 대신 해석 예외가 난다.
            _externalApiCallSubscriber = resolver.ResolveOrDefault<ISubscriber<ExternalApiCallEvent>>();
            _externalApiReturnSubscriber = resolver.ResolveOrDefault<ISubscriber<ExternalApiReturnEvent>>();
        }

        /// <summary>
        /// 다른 선택 매니저(FadeManager/SoundManager/UIManager)와 동일하게,
        /// 씬 전환으로 재생성되어 시작 로그가 중복 전송되지 않도록 파괴를 방지함.
        /// 중복 생성 시 기존 인스턴스를 유지하고 새로 생성된 객체를 파괴함.
        /// <para>
        /// 파생 클래스에서 override할 경우 반드시 base.Awake()를 호출할 것.
        /// 빠뜨리면 중복 생성 방어 로직이 누락되어 시작 로그가 중복 전송될 수 있음.
        /// </para>
        /// </summary>
        protected virtual void Awake()
        {
            if (SingletonGuard<ApiManagerBase>.CheckDuplicate(this, out _isOriginal))
            {
                return;
            }
        }

        /// <summary>
        /// 종료 로그 전송을 위해 종료 요청을 가로챌 수 있도록 이벤트를 구독함.
        /// InactivityTimer의 타임아웃 이벤트, 그리고 프로젝트 코드가 발행하는 MoveIdleEvent,
        /// 외부 API 호출/반환 이벤트도 함께 구독해 관련 로그를 자동으로 보냄.
        /// 파생 클래스에서 override할 경우 반드시 base.OnEnable()을 호출할 것.
        /// 빠뜨리면 구독이 누락되어 종료/idle/외부 API 로그가 전송되지 않음.
        /// </summary>
        protected virtual void OnEnable()
        {
            if (!_isOriginal) return;

            Application.wantsToQuit += OnWantsToQuit;
            _inactivityTimeoutSubscription = _inactivityTimeoutSubscriber?.Subscribe(_ => OnInactivityTimeout());
            _moveIdleSubscription = _moveIdleSubscriber?.Subscribe(_ => OnMoveIdle());
            _externalApiCallSubscription = _externalApiCallSubscriber?.Subscribe(e => OnExternalApiCall(e.RequestUrl));
            _externalApiReturnSubscription = _externalApiReturnSubscriber?.Subscribe(e => OnExternalApiReturn(e.IsSuccess, e.FailReason));
        }

        /// <summary>
        /// 구독을 해제함. 파생 클래스에서 override할 경우 반드시 base.OnDisable()을 호출할 것.
        /// </summary>
        protected virtual void OnDisable()
        {
            Application.wantsToQuit -= OnWantsToQuit;
            _inactivityTimeoutSubscription?.Dispose();
            _inactivityTimeoutSubscription = null;
            _moveIdleSubscription?.Dispose();
            _moveIdleSubscription = null;
            _externalApiCallSubscription?.Dispose();
            _externalApiCallSubscription = null;
            _externalApiReturnSubscription?.Dispose();
            _externalApiReturnSubscription = null;
        }

        /// <summary>
        /// 종료 요청을 한 번만 보류시키고 종료 로그를 보낸 뒤 다시 종료를 진행함.
        /// OnApplicationQuit에서 전송을 시작하면 응답을 받기 전에 프로세스가 사라져 로그가
        /// 유실되므로, 종료 자체를 잠깐 미룰 수 있는 wantsToQuit을 사용함.
        /// </summary>
        protected virtual bool OnWantsToQuit()
        {
            if (_isQuitConfirmed)
            {
                return true;
            }

            // 전송 중에 종료 요청이 또 들어와도 중복으로 시작하지 않음.
            if (!_isSendingExitLog)
            {
                _isSendingExitLog = true;
                // Alt+F4처럼 사유를 기록하지 않은 종료도 진행 중으로 표시해, 로그를 보내는 사이 재시작 요청이 이 종료를 덮어쓰지 않게 함.
                // 이때 끝낼 종료 코드도 정함. 자동 재시작 감시가 지켜보고 Alt+F4 재시작이 켜져 있으면 감시가 다시 켜는 코드가 됨.
                AutoRestartWatchdog.MarkUnattributedQuit();
                // 종료 로그가 서버에 마지막으로 도착하고 시간 상한을 온전히 쓰도록, 기다리던 단발성 로그는 버리고 보내는 중인 로그도 취소함.
                // 서버가 정상이면 로그 하나가 금방 나가 대기열은 거의 비어 있고, 남아 있다면 서버가 실패하는 중이라 기다려도 상한만 씀.
                ClosePendingLogQueue();
                SendExitLogThenQuitAsync().Forget();
            }

            return false;
        }

        /// <summary>
        /// 종료 로그 전송이 끝나면(성공·실패·시간 초과 무관) 종료를 다시 진행함.
        /// </summary>
        protected virtual async UniTaskVoid SendExitLogThenQuitAsync()
        {
            // 전송이 동기적으로 즉시 끝나는 경우(에디터·네트워크 미연결 등) 종료 재개가
            // OnWantsToQuit이 false를 반환하기도 전에 실행될 수 있으므로, 한 프레임 양보해
            // 종료 보류가 확정된 뒤에 진행함.
            await UniTask.Yield();

            try
            {
                await SendExitLogAsync();
            }
            catch (Exception e)
            {
                if (Logger != null) Logger.ZLogError($"[ApiManagerBase] Exception while sending exit log: {e.Message}");
            }
            finally
            {
                // 로그 전송 결과와 무관하게 종료는 반드시 진행되어야 함.
                _isQuitConfirmed = true;
                QuitApplication();
            }
        }

        /// <summary>
        /// 보류시켰던 종료를 플랫폼 환경(에디터 및 빌드)에 맞춰 재개함.
        /// 에디터의 플레이 모드 종료는 Application.Quit()으로 재개되지 않으므로 분기함.
        /// Unity는 처음 Application.Quit(코드)에 넘긴 종료 코드를 알려주지 않으므로 QuitReason.ExitCode로 끝냄.
        /// 인수 없이 끝내면 종료 코드가 0이 되어, 자동 재시작 감시가 일부러 끈 것으로 보고 다시 켜지 않기 때문(재시작 요청, Alt+F4 재시작).
        /// </summary>
        protected virtual void QuitApplication()
        {
#if UNITY_EDITOR
            EditorApplication.isPlaying = false;
#else
            Application.Quit(QuitReason.ExitCode);
#endif
        }

        /// <summary>
        /// Settings.json의 apiUrl로 종료 상태 메시지를 전송함. apiUrl이 비어 있으면 생략하며,
        /// 네트워크 어댑터가 끊겼거나 Windows가 인터넷 없음으로 판정하면 즉시 포기함(시작 로그와 달리 Windows 판정으로도 거름.
        /// 시작 로그로 판정을 보정한 경우는 어댑터만 봄, InternetConnectivity 참고). 종료를 늦추지 않도록 확인 전송에는 쓰지 않음.
        /// </summary>
        protected virtual async UniTask SendExitLogAsync()
        {
            // 주입 실패는 시작 로그(SendStartupLogAsync)가 원인과 함께 한 번 알리므로, 로그마다 반복해 남기지 않음.
            if (SettingsProvider == null)
            {
                return;
            }

            // 종료가 로그 때문에 무한정 막히지 않도록 전체 전송에 시간 상한을 둠.
            // 스레드 풀 타이머(CancelAfter)로 취소되면 이어지는 코드와 종료 호출이 메인 스레드 밖에서 돌 수 있어 PlayerLoop에서 취소함
            using CancellationTokenSource cts = new CancellationTokenSource();
            // 타이머를 CTS보다 먼저 멈춤(나중에 선언한 using이 먼저 해제됨). 남겨 두면 전송이 끝난 뒤 폐기된 CTS를 취소하려다 예외가 남
            using IDisposable timeout = cts.CancelAfterSlim(TimeSpan.FromSeconds(ExitLogTimeoutSeconds), DelayType.Realtime);

            try
            {
                Settings settings = await SettingsProvider.GetAsync(cts.Token);

                if (settings == null || string.IsNullOrEmpty(settings.apiUrl))
                {
                    if (Logger != null) Logger.ZLogInformation($"[ApiManagerBase] apiUrl is not set; skipping exit log.");
                    return;
                }

                // 누가 종료시켰는지(사용자의 Alt+F4/창 닫기, 프로젝트 코드의 QuitReason.Set, 재시작 요청)
                // 메시지에 남겨서 서버 로그만 보고도 원인을 구분할 수 있게 함.
                string message = BuildExitMessage(QuitReason.Current);
                string url = ZString.Concat(settings.apiUrl, Uri.EscapeDataString(message));

                await ApiRetryUtil.SendGetRequestWithRetryAsync(
                    url,
                    $"exit log ({message})",
                    Logger,
                    cts.Token,
                    ExitLogMaxAttemptCount,
                    ExitLogRetryDelaySeconds);
            }
            catch (OperationCanceledException)
            {
                if (Logger != null)
                {
                    Logger.ZLogWarning($"[ApiManagerBase] Exit log timed out after {ExitLogTimeoutSeconds}s; quitting anyway.");
                }
            }
        }

        /// <summary>
        /// 파생 클래스에서 다른 API 호출을 추가하려면 override 후 base.Start()를 호출할 것.
        /// </summary>
        protected virtual void Start()
        {
            if (!_isOriginal) return;

            SendStartupLogAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// 앱 시작 로그를 서버로 전송함.
        /// </summary>
        protected virtual async UniTaskVoid SendStartupLogAsync(CancellationToken cancellationToken)
        {
            // 주입 없이 컴포넌트만 붙인 경우 원인을 알기 어려운 NullReferenceException이 발생하므로
            // 무엇을 빠뜨렸는지 알려주고 중단함.
            if (SettingsProvider == null)
            {
                if (Logger != null)
                {
                    Logger.ZLogError($"[ApiManagerBase] AppSettingsProvider was not injected. Check that RegisterComponentInHierarchy<ApiManagerBase>() is registered on the LifetimeScope.");
                }
                else
                {
                    Debug.LogError("[ApiManagerBase] Dependencies were not injected. Check that RegisterComponentInHierarchy<ApiManagerBase>() is registered on the LifetimeScope.");
                }
                return;
            }

            try
            {
                Settings settings = await SettingsProvider.GetAsync(cancellationToken);

                if (settings == null || string.IsNullOrEmpty(settings.apiUrl))
                {
                    if (Logger != null) Logger.ZLogInformation($"[ApiManagerBase] apiUrl is not set; skipping startup log.");
                    return;
                }

                string today = DateTime.Now.ToString("yyyy-MM-dd");
                bool alreadyLoggedToday = PlayerPrefs.GetString(LastStartupLogDateKey, string.Empty) == today;
                string message = BuildStartupMessage(AutoRestartWatchdog.WasRestarted, alreadyLoggedToday);
                string url = ZString.Concat(settings.apiUrl, Uri.EscapeDataString(message));

                // 시작 로그는 Windows의 인터넷 판정으로 거르지 않음. 판정이 틀린 망(확인 주소를 막은 망, LAN 안 서버)에서도
                // 서버에 닿는지 실제로 확인하고, 닿으면 이후 전송이 그 판정에 막히지 않게 하기 위함(InternetConnectivity 참고).
                // 부팅 직후 Windows 판정이 아직 끝나지 않았어도 막히지 않고, 인터넷이 늦게 연결되면 재시도 중에 전송됨.
                bool success = await ApiRetryUtil.SendGetRequestWithRetryAsync(url, $"startup log ({message})", Logger, cancellationToken,
                    requireInternetAccess: false);

                if (success)
                {
                    // Windows가 인터넷 연결됨이라고 하지 않는 채 시작 로그가 닿았다면 그 판정을 믿을 수 없으므로 이후 판정에서 무시하게 함.
                    // apiUrl로 보내는 로그(시작 로그·확인 전송)가 아닌 요청의 성공은 근거로 쓰지 않음. 같은 LAN 안 서버 요청이 성공해도
                    // 인터넷이 있다는 뜻은 아니기 때문임.
                    InternetConnectivity.ReportServerReached(Logger);

                    // 같은 날 재실행 시 "재시작"으로 구분되도록, 전송이 실제로 성공했을 때만 날짜를 갱신함.
                    PlayerPrefs.SetString(LastStartupLogDateKey, today);
                    PlayerPrefs.Save();
                }
            }
            catch (OperationCanceledException)
            {
                // 오브젝트 파괴로 인한 정상적인 취소
            }
            catch (Exception e)
            {
                if (Logger != null) Logger.ZLogError($"[ApiManagerBase] Exception while sending startup log: {e.Message}");
            }
        }

        /// <summary>
        /// 시작 로그 메시지를 고름. 자동 재시작 감시가 다시 켠 실행이면 "start (auto restart)"(그날 처음이어도 감시가 켠 것을 우선함),
        /// 같은 날 시작 로그를 이미 보낸 뒤 사람이 다시 켰으면 "start (user restart)", 그날 처음이면 "start".
        /// </summary>
        internal static string BuildStartupMessage(bool wasAutoRestarted, bool alreadyLoggedToday)
        {
            if (wasAutoRestarted) return AutoRestartStartupMessage;
            return alreadyLoggedToday ? UserRestartStartupMessage : StartupMessage;
        }

        /// <summary>
        /// 종료 로그 메시지 "end ({reason})"를 조립함. reason은 QuitReason.Current(예: "Alt + F4", "Monitor Reconnect").
        /// </summary>
        internal static string BuildExitMessage(string reason)
        {
            return ZString.Concat(ExitLogMessage, " (", reason, ")");
        }

        /// <summary>
        /// InactivityTimer 타임아웃 이벤트(<see cref="InactivityTimeoutEvent"/>) 수신 시 호출되는 가상 핸들러.
        /// 기본 동작은 <see cref="SendMoveIdleTimeoutLogAsync"/>를 호출하여 move_idle_timeout 로그를 전송함.
        /// 아웃트로(마지막 씬)처럼 타임아웃이 발생해도 중도 이탈이 아닌 정상 관람 완료(move_idle)로 집계되어야
        /// 하는 등 씬별/조건별 분기가 필요한 경우 파생 클래스에서 override할 것.
        /// </summary>
        protected virtual void OnInactivityTimeout()
        {
            SendMoveIdleTimeoutLogAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// 대기 화면 복귀 이벤트(<see cref="MoveIdleEvent"/>) 수신 시 호출되는 가상 핸들러.
        /// 기본 동작은 <see cref="SendMoveIdleLogAsync"/>를 호출하여 move_idle 로그를 전송함.
        /// 조건에 따라 로그 전송 방식을 커스텀해야 하는 경우 파생 클래스에서 override할 것.
        /// </summary>
        protected virtual void OnMoveIdle()
        {
            SendMoveIdleLogAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// 외부 API 호출 이벤트(<see cref="ExternalApiCallEvent"/>) 수신 시 호출되는 가상 핸들러.
        /// 기본 동작은 <see cref="SendExternalApiCallLogAsync"/>를 호출하여 "Call API {requestUrl}" 로그를 전송함.
        /// 조건에 따라 로그 전송 방식을 커스텀해야 하는 경우 파생 클래스에서 override할 것.
        /// </summary>
        protected virtual void OnExternalApiCall(string requestUrl)
        {
            SendExternalApiCallLogAsync(requestUrl, this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// 외부 API 반환 이벤트(<see cref="ExternalApiReturnEvent"/>) 수신 시 호출되는 가상 핸들러.
        /// 기본 동작은 <see cref="SendExternalApiReturnLogAsync"/>를 호출하여 "Return OK" 또는
        /// "Return fail"(<paramref name="failReason"/>이 있으면 "Return fail: {failReason}") 로그를 전송함.
        /// 조건에 따라 로그 전송 방식을 커스텀해야 하는 경우 파생 클래스에서 override할 것.
        /// </summary>
        protected virtual void OnExternalApiReturn(bool isSuccess, string failReason = null)
        {
            SendExternalApiReturnLogAsync(isSuccess, failReason, this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// "최초 화면"이 별도 씬인지 같은 씬의 첫 패널인지는 프로젝트마다 다르므로, 언제
        /// 그 화면으로 돌아갔는지는 이 클래스가 자동으로 판단하지 않음. 대신 OnEnable에서
        /// MoveIdleEvent를 구독해 이 메서드를 자동으로 호출하므로, 프로젝트 코드는 실제로
        /// idle 화면에 진입하는 지점에서 IPublisher&lt;MoveIdleEvent&gt;.Publish만 호출하면
        /// 됨(ApiManagerBase를 직접 참조하지 않아도 됨). 이 메서드를 직접 호출해도 무방함.
        /// InactivityTimer의 타임아웃으로 돌아간 경우는 <see cref="SendMoveIdleTimeoutLogAsync"/>를
        /// 대신 호출할 것(이 클래스가 InactivityTimeoutEvent를 직접 구독해 자동으로 호출함).
        /// <para>
        /// 로그를 대기열에 넣고 바로 돌아오므로 await 해도 전송 완료를 기다리지 않음(전송은 뒤에서 넣은 순서대로 이어짐, 클래스 설명 참고).
        /// 다른 스레드에서 불러도 됨. <paramref name="cancellationToken"/>이 보내기 전에 취소되면 이 로그는 보내지 않으며, 보내기 시작한 로그는 끝까지 보냄.
        /// 아래 단발성 로그 메서드(SendMoveIdleTimeoutLogAsync, SendExternalApi*LogAsync)도 모두 같음.
        /// </para>
        /// </summary>
        public virtual UniTask SendMoveIdleLogAsync(CancellationToken cancellationToken = default)
        {
            EnqueueLog(MoveIdleMessage, cancellationToken);
            return UniTask.CompletedTask;
        }

        /// <summary>
        /// InactivityTimer가 타임아웃되어 idle 화면으로 돌아간 경우 전용. OnEnable에서
        /// InactivityTimeoutEvent를 구독해 이 메서드를 자동으로 호출하므로 보통 직접 호출할
        /// 일은 없음. 일반적인 idle 복귀(예: 콘텐츠 종료 버튼)는 <see cref="SendMoveIdleLogAsync"/>를
        /// 쓸 것(직접 호출하거나 MoveIdleEvent를 발행하면 자동으로 호출됨).
        /// 대기열에 넣고 바로 돌아옴(<see cref="SendMoveIdleLogAsync"/> 참고).
        /// </summary>
        public virtual UniTask SendMoveIdleTimeoutLogAsync(CancellationToken cancellationToken = default)
        {
            EnqueueLog(MoveIdleTimeoutMessage, cancellationToken);
            return UniTask.CompletedTask;
        }

        /// <summary>
        /// 외부 API(wavespeed, gpt 등) 호출 시작 로그("Call API {requestUrl}")를 서버에 보냄.
        /// 직접 호출하거나 <see cref="ExternalApiCallEvent"/>를 발행하면 자동으로 호출됨.
        /// 대기열에 넣고 바로 돌아오므로 외부 API를 호출하기 직전에 await 해도 호출이 늦어지지 않고, 뒤에 넣은 Return 로그보다 먼저 도착함
        /// (<see cref="SendMoveIdleLogAsync"/> 참고).
        /// </summary>
        public virtual UniTask SendExternalApiCallLogAsync(string requestUrl, CancellationToken cancellationToken = default)
        {
            EnqueueLog(ZString.Concat(ExternalApiCallPrefix, requestUrl), cancellationToken);
            return UniTask.CompletedTask;
        }

        /// <summary>
        /// 외부 API(wavespeed, gpt 등) 호출 결과 로그를 서버에 보냄. 성공 시 "Return OK",
        /// 실패 시 "Return fail"(<paramref name="failReason"/>이 있으면 "Return fail: {failReason}")을 보냄.
        /// 직접 호출하거나 <see cref="ExternalApiReturnEvent"/>를 발행하면 자동으로 호출됨.
        /// 대기열에 넣고 바로 돌아옴(<see cref="SendMoveIdleLogAsync"/> 참고).
        /// </summary>
        public virtual UniTask SendExternalApiReturnLogAsync(bool isSuccess, string failReason = null, CancellationToken cancellationToken = default)
        {
            EnqueueLog(BuildReturnMessage(isSuccess, failReason), cancellationToken);
            return UniTask.CompletedTask;
        }

        /// <summary>
        /// "Return OK" 또는 "Return fail"(사유가 있으면 "Return fail: {failReason}") 메시지를 조립함.
        /// </summary>
        private static string BuildReturnMessage(bool isSuccess, string failReason)
        {
            if (isSuccess) return ExternalApiReturnOkMessage;
            if (string.IsNullOrEmpty(failReason)) return ExternalApiReturnFailMessage;
            return ZString.Concat(ExternalApiReturnFailMessage, ": ", failReason);
        }

        /// <summary>
        /// 예외 메시지를 실패 사유로 자동 전송하기 전에 URL 쿼리 스트링을 제거함. 실패한 요청의 URL이
        /// 예외 메시지에 그대로 담기는 HTTP 클라이언트가 있는데, 쿼리 스트링에는 API 키·토큰 등이
        /// 담기는 경우가 많아 그대로 사내 로그 서버로 전송하면 유출될 수 있음.
        /// <para>
        /// 호출자가 <see cref="SendExternalApiReturnLogAsync"/>/<see cref="SendExternalApiReturnFailLogAsync"/>에
        /// 직접 넘기는 failReason에는 적용하지 않음. 그 값은 호출자가 내용을 직접 통제하므로 여기서
        /// 임의로 잘라내면 오히려 의도한 정보가 가려질 수 있음. 이 메서드는 예외에서 자동으로
        /// 캡처되는 <see cref="ExecuteWithExternalApiLoggingAsync{T}"/> 경로에만 적용함.
        /// </para>
        /// </summary>
        private static string SanitizeFailReason(string message)
        {
            if (string.IsNullOrEmpty(message)) return message;
            return FailReasonQueryStringPattern.Replace(message, "?[REDACTED]");
        }

        /// <summary>
        /// 외부 API 호출 성공 로그("Return OK")를 서버에 보냄. 대기열에 넣고 바로 돌아옴(<see cref="SendMoveIdleLogAsync"/> 참고).
        /// </summary>
        public virtual UniTask SendExternalApiReturnSuccessLogAsync(CancellationToken cancellationToken = default)
        {
            return SendExternalApiReturnLogAsync(true, null, cancellationToken);
        }

        /// <summary>
        /// 외부 API 호출 실패 로그("Return fail", <paramref name="failReason"/>이 있으면
        /// "Return fail: {failReason}")를 서버에 보냄. 대기열에 넣고 바로 돌아옴(<see cref="SendMoveIdleLogAsync"/> 참고).
        /// </summary>
        public virtual UniTask SendExternalApiReturnFailLogAsync(string failReason = null, CancellationToken cancellationToken = default)
        {
            return SendExternalApiReturnLogAsync(false, failReason, cancellationToken);
        }

        /// <summary>
        /// 외부 API 호출 전후로 서버에 Call/Return 로그를 자동 전송하며 비동기 작업을 수행하는 헬퍼 메서드.
        /// 시작 시 "Call API {requestUrl}"을, 성공 시 "Return OK", 예외 발생 시 "Return fail: {예외 메시지}"를 보내고 예외는 다시 throw함.
        /// 로그는 대기열에 넣기만 하므로 실제 API 호출과 결과 반환이 늦어지지 않으며, 대기열이 넣은 순서대로 보내 서버 로그의 Call → Return 순서가 지켜짐(토큰이 Call 로그를 보내기 전에 취소되면 Call 로그는 건너뛰고 Return 로그만 남음).
        /// 예외 메시지에 URL 쿼리 스트링이 포함돼 있으면 <see cref="SanitizeFailReason"/>이 제거한 뒤 보냄.
        /// </summary>
        public virtual async UniTask<T> ExecuteWithExternalApiLoggingAsync<T>(string requestUrl, Func<UniTask<T>> apiAction, CancellationToken cancellationToken = default)
        {
            if (apiAction == null)
            {
                throw new ArgumentNullException(nameof(apiAction));
            }

            SendExternalApiCallLogAsync(requestUrl, cancellationToken).Forget();
            T result;
            try
            {
                result = await apiAction();
            }
            catch (Exception ex)
            {
                // apiAction 실행 도중 전달된 토큰이 취소되었더라도 Return fail 로그가 빠지지 않도록 토큰 없이 넣음(파괴되면 대기열이 버림).
                SendExternalApiReturnFailLogAsync(SanitizeFailReason(ex.Message)).Forget();
                throw;
            }

            // 메서드가 돌아온 뒤 보내므로 호출자가 곧바로 토큰을 취소해도 Return OK가 빠지지 않도록 토큰 없이 넣음(파괴되면 대기열이 버림).
            SendExternalApiReturnSuccessLogAsync().Forget();
            return result;
        }

        /// <summary>
        /// 반환값이 없는 외부 API 호출 전후로 서버에 Call/Return 로그를 자동 전송하며 비동기 작업을 수행하는 헬퍼 메서드.
        /// 로그 전송 방식과 순서는 반환값이 있는 오버로드와 같음(로그를 대기열에 넣기만 하고, Call → Return 순서로 도착함).
        /// </summary>
        public virtual async UniTask ExecuteWithExternalApiLoggingAsync(string requestUrl, Func<UniTask> apiAction, CancellationToken cancellationToken = default)
        {
            if (apiAction == null)
            {
                throw new ArgumentNullException(nameof(apiAction));
            }

            SendExternalApiCallLogAsync(requestUrl, cancellationToken).Forget();
            try
            {
                await apiAction();
            }
            catch (Exception ex)
            {
                // apiAction 실행 도중 전달된 토큰이 취소되었더라도 Return fail 로그가 빠지지 않도록 토큰 없이 넣음(파괴되면 대기열이 버림).
                SendExternalApiReturnFailLogAsync(SanitizeFailReason(ex.Message)).Forget();
                throw;
            }

            // 메서드가 돌아온 뒤 보내므로 호출자가 곧바로 토큰을 취소해도 Return OK가 빠지지 않도록 토큰 없이 넣음(파괴되면 대기열이 버림).
            SendExternalApiReturnSuccessLogAsync().Forget();
        }

        /// <summary>
        /// 단발성 로그를 대기열에 넣고, 전송 루프가 돌고 있지 않으면 시작함. 전송을 기다리지 않고 바로 돌아오며 다른 스레드에서 불러도 됨.
        /// 기다리는 로그가 <see cref="MaxPendingLogCount"/>개면 가장 오래된 것을 버리고 넣음. 파괴·종료 중이라 대기열이 닫혔으면 넣지 않음.
        /// </summary>
        protected virtual void EnqueueLog(string message, CancellationToken cancellationToken)
        {
            lock (_pendingLogs)
            {
                if (_isPendingLogQueueClosed)
                {
                    if (Logger != null) Logger.ZLogWarning($"[ApiManagerBase] Quitting or destroyed; not sending log: {message}");
                    return;
                }

                while (_pendingLogs.Count > 0 && _pendingLogs.Count >= MaxPendingLogCount)
                {
                    PendingLog dropped = _pendingLogs.Dequeue();
                    if (Logger != null) Logger.ZLogWarning($"[ApiManagerBase] Too many logs waiting to be sent (limit {MaxPendingLogCount}); dropping the oldest: {dropped.Message}");
                }

                _pendingLogs.Enqueue(new PendingLog(message, cancellationToken));

                if (_isSendingPendingLogs) return;
                _isSendingPendingLogs = true;
            }

            SendPendingLogsAsync().Forget();
        }

        /// <summary>
        /// 대기열의 로그를 넣은 순서대로 하나씩 보내는 전송 루프. 인스턴스마다 한 번에 하나만 돌고, 대기열이 비면 끝남
        /// (다음 로그가 들어오면 EnqueueLog가 다시 시작함). 다른 스레드에서 넣은 로그도 메인 스레드로 넘어와 보냄.
        /// 파괴되거나 종료 로그를 보내기 시작하면 보내는 중인 로그를 취소하고 끝남.
        /// </summary>
        protected virtual async UniTaskVoid SendPendingLogsAsync()
        {
            // 파괴 토큰(Unity API)과 전송(설정 읽기, Time)은 메인 스레드에서만 쓸 수 있음. 이미 메인 스레드면 기다리지 않고 이어짐.
            await UniTask.SwitchToMainThread();

            while (TryTakePendingLog(out PendingLog log))
            {
                // 기다리는 동안 넘긴 토큰이 취소됐으면 이 로그만 건너뜀.
                if (log.CancellationToken.IsCancellationRequested) continue;

                try
                {
                    if (_pendingLogsCts == null)
                    {
                        // 파괴 토큰과 이어, base.OnDestroy()를 부르지 않은 파생 클래스나 켜진 적 없이 파괴된 경우도 멈추게 함.
                        _pendingLogsCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
                    }

                    if (_sendPendingLog == null) _sendPendingLog = SendSimpleLogAsync;

                    await _sendPendingLog(log.Message, _pendingLogsCts.Token);
                }
                catch (OperationCanceledException)
                {
                    // 파괴·종료로 취소됨. 다음 TryTakePendingLog가 닫히거나 취소된 대기열을 보고 끝냄.
                }
                catch (Exception e)
                {
                    // 한 로그의 예외로 루프가 끝나 뒤 로그가 남지 않도록 남기고 이어감.
                    if (Logger != null) Logger.ZLogError($"[ApiManagerBase] Exception while sending log ({log.Message}): {e.Message}");
                }
            }
        }

        /// <summary>
        /// 전송 루프가 다음에 보낼 로그를 꺼냄. 대기열이 비었거나 닫혔거나 취소됐으면 전송 중 표시를 내리고 false를 돌려줌.
        /// 표시를 세우는 EnqueueLog와 같은 잠금 안에서 내려, 그 사이 들어온 로그가 루프 없이 남거나 루프가 둘 도는 일이 없게 함.
        /// </summary>
        private bool TryTakePendingLog(out PendingLog log)
        {
            lock (_pendingLogs)
            {
                bool isCanceled = _pendingLogsCts != null && _pendingLogsCts.IsCancellationRequested;
                if (!_isPendingLogQueueClosed && !isCanceled && _pendingLogs.Count > 0)
                {
                    log = _pendingLogs.Dequeue();
                    return true;
                }

                _isSendingPendingLogs = false;
                log = default;
                return false;
            }
        }

        /// <summary>
        /// 대기열을 닫음. 기다리던 로그를 버리고 보내는 중인 로그를 취소하며, 이후 들어오는 로그는 받지 않음.
        /// 파괴될 때와 종료 로그를 보내기 시작할 때 부름.
        /// </summary>
        protected virtual void ClosePendingLogQueue()
        {
            int droppedCount;
            lock (_pendingLogs)
            {
                if (_isPendingLogQueueClosed) return;

                _isPendingLogQueueClosed = true;
                droppedCount = _pendingLogs.Count;
                _pendingLogs.Clear();
            }

            // Cancel이 보내는 중인 로그의 대기를 그 자리에서 끝내 전송 루프가 이 안에서 이어질 수 있으므로, 필드를 먼저 비운 뒤 취소함.
            CancellationTokenSource cts = _pendingLogsCts;
            if (cts != null)
            {
                _pendingLogsCts = null;
                cts.Cancel();
                cts.Dispose();
            }

            if (droppedCount > 0 && Logger != null)
            {
                Logger.ZLogWarning($"[ApiManagerBase] Stopped sending logs; dropped {droppedCount} log(s) still waiting to be sent.");
            }
        }

        /// <summary>
        /// 대기열이 로그 한 건을 보낼 때 부르는 처리를 바꿈. 에디터에서는 실제 전송을 생략하므로, 테스트가 응답하지 않거나
        /// 503을 돌려주는 서버로 직접 보내 대기열의 순서·취소를 확인할 때만 씀.
        /// </summary>
        internal void SetPendingLogSenderForTesting(Func<string, CancellationToken, UniTask> sender)
        {
            _sendPendingLog = sender;
        }

        /// <summary>
        /// 대기열 전송 루프가 단발성 상태 메시지(move_idle·외부 API 호출/반환 로그 등) 한 건을 보내는 경로.
        /// 종료 로그와 달리 ApiRetryUtil의 기본 재시도 정책(최대 10회, 3초 간격)으로 보내되, 시도마다 시간 제한(기본 10초)을 둠.
        /// Windows 판정 때문에 막혀 있으면 일정 간격마다 확인 전송으로도 씀(<see cref="SendInternetProbeLogAsync"/>).
        /// </summary>
        protected virtual async UniTask SendSimpleLogAsync(string message, CancellationToken cancellationToken)
        {
            // 주입 실패는 시작 로그(SendStartupLogAsync)가 원인과 함께 한 번 알리므로, 로그마다 반복해 남기지 않음.
            if (SettingsProvider == null)
            {
                return;
            }

            try
            {
                Settings settings = await SettingsProvider.GetAsync(cancellationToken);

                if (settings == null || string.IsNullOrEmpty(settings.apiUrl))
                {
                    if (Logger != null) Logger.ZLogInformation($"[ApiManagerBase] apiUrl is not set; skipping log: {message}");
                    return;
                }

                string url = ZString.Concat(settings.apiUrl, Uri.EscapeDataString(message));

                // 시작 로그로 보정하지 못한 채 Windows 판정 때문에 막혀 있으면, InternetProbeIntervalSeconds마다 이 로그 하나를
                // 판정으로 거르지 않고 보내 서버에 닿는지 다시 확인함(InternetConnectivity 참고).
                if (InternetConnectivity.TryStartProbe(Time.realtimeSinceStartupAsDouble, InternetProbeIntervalSeconds))
                {
                    await SendInternetProbeLogAsync(url, message, cancellationToken);
                    return;
                }

                // 대기열이 하나씩 보내므로, 연결만 받고 응답하지 않는 서버에 한 로그가 무기한 묶이면 뒤 로그가 모두 막힘. 그래서 시작·종료 로그와
                // 달리 시도마다 시간 제한(ApiRetryUtil.DefaultAttemptTimeoutSeconds)을 둠. 서버가 그보다 늦게 응답하면 같은 로그가 두 번 기록될 수 있음.
                // 응답 본문은 쓰지 않으며, 에디터·디벨롭 빌드에서는 전처럼 보내지 않음.
                await ApiRetryUtil.GetTextWithRetryAsync(url, message, Logger, cancellationToken, skipInEditorAndDevelopmentBuild: true);
            }
            catch (OperationCanceledException)
            {
                // 오브젝트 파괴 등으로 인한 정상적인 취소
            }
            catch (Exception e)
            {
                if (Logger != null) Logger.ZLogError($"[ApiManagerBase] Exception while sending log ({message}): {e.Message}");
            }
        }

        /// <summary>
        /// Windows 판정 때문에 막혀 있던 로그 하나를 판정으로 거르지 않고 한 번만 보내, 서버에 닿으면 판정을 보정함.
        /// 막혀 있으면 어차피 보내지 않았을 로그라 재시도하지 않음(인터넷이 정말 없으면 실패 로그만 늘어나기 때문임).
        /// 다른 단발성 로그와 같은 이유로 시도에 시간 제한(기본 10초)을 둠.
        /// </summary>
        protected virtual async UniTask SendInternetProbeLogAsync(string url, string message, CancellationToken cancellationToken)
        {
            if (Logger != null) Logger.ZLogInformation($"[ApiManagerBase] Windows reports no internet access; sending this log once to check whether the server is reachable: {message}");

            (bool isSuccess, string responseText) result = await ApiRetryUtil.GetTextWithRetryAsync(url, message, Logger, cancellationToken,
                maxAttemptCount: 1, skipInEditorAndDevelopmentBuild: true, requireInternetAccess: false);

            if (result.isSuccess)
            {
                InternetConnectivity.ReportServerReached(Logger);
            }
        }

        /// <summary>
        /// 단발성 로그 대기열을 닫아 남은 로그를 버리고 전송 루프를 멈추며, 원본 인스턴스일 때만 싱글톤 점유를 해제함.
        /// </summary>
        protected virtual void OnDestroy()
        {
            ClosePendingLogQueue();
            SingletonGuard<ApiManagerBase>.Release(_isOriginal);
        }

        /// <summary>
        /// 대기열에 넣은 단발성 로그 한 건. 보낼 메시지와, 보내기 전에 취소됐는지 확인할 호출자의 토큰을 담음.
        /// </summary>
        private readonly struct PendingLog
        {
            public readonly string Message;
            public readonly CancellationToken CancellationToken;

            /// <summary>
            /// 메시지와 호출자의 토큰으로 대기열 항목을 만듦.
            /// </summary>
            public PendingLog(string message, CancellationToken cancellationToken)
            {
                Message = message;
                CancellationToken = cancellationToken;
            }
        }
    }
}
