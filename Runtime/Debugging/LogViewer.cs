using System;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VContainer;
using ZLogger;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 앱 안에서 Unity 로그를 보는 로그 뷰어. 로그를 받아 두다가 <see cref="Toggle"/>(기본 D 키, GameManagerBase)로 화면 전체에 띄움.
    /// 로그·경고·오류 거르기, 같은 로그 묶기, 검색, 스택 추적, 로그마다의 시각·장면·메모리·FPS, 그래프, 시스템 정보, 복사·파일 저장을 제공함.
    /// 화면은 같은 오브젝트의 <see cref="LogViewerGUI"/> 가 그리며, 닫아 둔 동안에는 그 컴포넌트를 꺼 OnGUI가 불리지 않게 함.
    /// 보기 설정(거르기·묶기·표시 항목·글자 크기)은 PlayerPrefs에 남김. 열림 상태는 남기지 않아 앱을 켤 때 늘 닫혀 있음.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-12000)]
    public sealed class LogViewer : MonoBehaviour
    {
        /// <summary>한 줄 높이(픽셀)의 기본값과 범위. 글자 크기는 그 절반.</summary>
        public const float DefaultSize = 32f;
        public const float MinSize = 16f;
        public const float MaxSize = 64f;

        /// <summary>FPS를 다시 재는 간격(초)과 그 사이 최소 프레임 수.</summary>
        private const float FpsInterval = 0.25f;
        private const int FpsMinFrames = 10;

        private const string PrefsPrefix = "HuliacDev.LogViewer.";
        private const string SaveFileName = "logs.txt";

        /// <summary>빌드 정보 파일 이름(StreamingAssets 안). Editor의 BuildInfoWriter와 같아야 함.</summary>
        public const string BuildInfoFileName = "build_info";

        private static LogViewer _instance;

        [Tooltip("로그와 샘플이 쓰는 메모리 상한(MB). 넘으면 모두 지움.")]
        [SerializeField, Min(1f)] private float maxSizeMb = 20f;

        private readonly LogStore _store = new LogStore();
        private Func<LogSample> _sampleFactory;
        private ILogger<LogViewer> _logger;
        private LogViewerGUI _gui;
        private GameObject _blocker;
        private string _sceneName = string.Empty;
        private string _startedAt = string.Empty;
        private string _buildInfo = string.Empty;
        private string _fpsText = "-";
        private string _memoryText = "0.0";
        private string _timeText = "0.0";
        private float _fps = LogSample.NoFps;
        private float _gcMemoryMb;
        private float _fpsWindowStart;
        private float _size = DefaultSize;
        private int _fpsFrames;
        private bool _visible;

        /// <summary>정보 화면의 사용자 칸에 보일 글(설치 장소, 기기 번호 등). 프로젝트가 정함.</summary>
        public string UserData { get; set; } = string.Empty;

        /// <summary>화면에 떠 있는지.</summary>
        public bool IsVisible => _visible;

        /// <summary>로그 보관소. 화면과 테스트에서 씀.</summary>
        public LogStore Store => _store;

        internal float Size
        {
            get => _size;
            set => _size = Mathf.Clamp(Mathf.Round(value), MinSize, MaxSize);
        }

        internal string SceneName => _sceneName;
        internal string StartedAt => _startedAt;
        internal string BuildInfo => _buildInfo;
        internal string FpsText => _fpsText;
        internal string MemoryText => _memoryText;
        internal string TimeText => _timeText;
        internal float GcMemoryMb => _gcMemoryMb;

        // 보기 설정. 화면(LogViewerGUI)이 바꾸고 닫을 때·끝날 때 PlayerPrefs에 남김.
        internal bool ClearOnSceneLoad;
        internal bool ShowTime;
        internal bool ShowScene;
        internal bool ShowMemory;
        internal bool ShowFps;
        internal bool ShowGraph;
        internal bool ShowClearOnSceneLoadButton = true;
        internal bool ShowTimeButton = true;
        internal bool ShowSceneButton = true;
        internal bool ShowMemoryButton = true;
        internal bool ShowFpsButton = true;
        internal bool ShowSearch = true;
        internal bool ShowCopyButton = true;
        internal bool ShowSaveButton = true;

        /// <summary>선택적 로거 주입. 주입이 없으면 저장 경로 등 안내 로그를 남기지 않음.</summary>
        [Inject]
        public void Construct(ILogger<LogViewer> logger)
        {
            _logger = logger;
        }

        /// <summary>화면을 띄움.</summary>
        public void Show()
        {
            if (_visible) return;

            _visible = true;
            RefreshStatusTexts();
            SetBlockerActive(true);
            if (_gui) _gui.enabled = true;
        }

        /// <summary>화면을 닫고 보기 설정을 남김.</summary>
        public void Hide()
        {
            if (!_visible) return;

            _visible = false;
            SetBlockerActive(false);
            if (_gui) _gui.enabled = false;
            SavePrefs();
        }

        /// <summary>열려 있으면 닫고, 닫혀 있으면 띄움.</summary>
        public void Toggle()
        {
            if (_visible) Hide();
            else Show();
        }

        /// <summary>모든 로그를 지움.</summary>
        public void Clear()
        {
            _store.Clear();
        }

        /// <summary>
        /// 받은 모든 로그를 persistentDataPath의 logs.txt에 씀(종류, 문장, 스택 순). 쓴 경로를 돌려줌. 실패하면 null.
        /// </summary>
        public string SaveToFile()
        {
            string path = Path.Combine(Application.persistentDataPath, SaveFileName);
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < _store.All.Count; i++)
            {
                LogEntry entry = _store.All[i];
                builder.Append(entry.UnityType.ToString()).Append('\n')
                    .Append(entry.Condition).Append('\n')
                    .Append(entry.StackTrace).Append('\n');
            }

            try
            {
                File.WriteAllText(path, builder.ToString());
                if (_logger != null) _logger.ZLogInformation($"[LogViewer] Saved {_store.All.Count} logs to {path}");
                return path;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (_logger != null) _logger.ZLogWarning($"[LogViewer] Could not save logs to {path}: {e.Message}");
                return null;
            }
        }

        private void Awake()
        {
            if (_instance && _instance != this)
            {
                // 중복 인스턴스는 로그를 받지 않음. 화면 컴포넌트도 함께 꺼 둠.
                if (TryGetComponent(out LogViewerGUI duplicateGui)) duplicateGui.enabled = false;
                Destroy(this);
                return;
            }

            _instance = this;
            if (!transform.parent) DontDestroyOnLoad(gameObject);

            _sampleFactory = CreateSample;
            // 지운 뒤 남기는 안내 한 줄만으로 다시 넘지 않게 1MB보다 작게 두지 않음.
            _store.MaxSizeMb = Mathf.Max(1f, maxSizeMb);
            _store.Cleared += OnStoreCleared;
            _startedAt = DateTime.Now.ToString(CultureInfo.CurrentCulture);
            _buildInfo = ReadBuildInfo();
            _sceneName = SceneManager.GetActiveScene().name;
            _fpsWindowStart = Time.realtimeSinceStartup;
            LoadPrefs();

            if (!TryGetComponent(out _gui)) _gui = gameObject.AddComponent<LogViewerGUI>();
            _gui.enabled = false;

            Application.logMessageReceivedThreaded += OnLogReceived;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        private void OnDestroy()
        {
            if (_instance != this) return;

            _instance = null;
            Application.logMessageReceivedThreaded -= OnLogReceived;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            _store.Cleared -= OnStoreCleared;
            if (_blocker) Destroy(_blocker);
        }

        private void OnApplicationQuit()
        {
            SavePrefs();
        }

        /// <summary>받아 둔 로그를 넣고 FPS·메모리를 잼. 표시용 글자는 FPS를 잴 때(0.25초마다)만 새로 만듦.</summary>
        private void Update()
        {
            _gcMemoryMb = GC.GetTotalMemory(false) / (1024f * 1024f);
            _store.DrainPending(_sampleFactory);

            _fpsFrames++;
            float now = Time.realtimeSinceStartup;
            float elapsed = now - _fpsWindowStart;
            if (elapsed > FpsInterval && _fpsFrames > FpsMinFrames)
            {
                _fps = _fpsFrames / elapsed;
                _fpsFrames = 0;
                _fpsWindowStart = now;
                if (_visible) RefreshStatusTexts();
            }
        }

        private void RefreshStatusTexts()
        {
            _fpsText = _fps >= 0f ? _fps.ToString("0.000") : "-";
            _memoryText = _gcMemoryMb.ToString("0.0");
            _timeText = Time.realtimeSinceStartup.ToString("0.0");
        }

        private LogSample CreateSample()
        {
            return new LogSample(Time.realtimeSinceStartup, _sceneName, _gcMemoryMb, _fps);
        }

        private void OnLogReceived(string condition, string stackTrace, LogType type)
        {
            _store.Enqueue(condition, stackTrace, type);
        }

        /// <summary>
        /// 메모리 상한을 넘겨 지웠음을 로그 목록 첫 줄로 남김. Unity 로그로 남기면 다시 이 뷰어로 들어오므로 보관소에 직접 넣음.
        /// </summary>
        /// <summary>
        /// 빌드할 때 Editor의 BuildInfoWriter가 StreamingAssets에 쓴 빌드 정보(빌드한 컴퓨터와 시각)를 읽음.
        /// Editor에서는 "Editor"와 함께 마지막 빌드 정보를 보여 줌.
        /// </summary>
        private static string ReadBuildInfo()
        {
            string text;
            try
            {
                string path = Path.Combine(Application.streamingAssetsPath, BuildInfoFileName);
                text = File.Exists(path) ? File.ReadAllText(path).Trim() : "(no build info)";
            }
            catch (Exception exception)
            {
                text = "(cannot read build info: " + exception.Message + ")";
            }

#if UNITY_EDITOR
            return "Editor  (last build: " + text + ")";
#else
            return text;
#endif
        }

        private void OnStoreCleared(float limitMb)
        {
            _store.Add($"[LogViewer] Logs exceeded {limitMb:0.#} MB and were cleared.", string.Empty, LogType.Log, CreateSample());
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (ClearOnSceneLoad && mode == LoadSceneMode.Single) _store.Clear(false);
            _sceneName = SceneManager.GetActiveScene().name;
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            _sceneName = next.name;
        }

        /// <summary>
        /// 화면 아래 uGUI가 함께 눌리지 않게 맨 위 캔버스에 클릭만 막는 그래픽을 띄움. 처음 띄울 때 만듦.
        /// </summary>
        private void SetBlockerActive(bool active)
        {
            if (!_blocker)
            {
                if (!active) return;

                _blocker = new GameObject("LogViewerInputBlocker", typeof(RectTransform));
                _blocker.transform.SetParent(transform, false);
                Canvas canvas = _blocker.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = short.MaxValue;
                _blocker.AddComponent<GraphicRaycaster>();

                GameObject area = new GameObject("Blocker", typeof(RectTransform));
                area.transform.SetParent(_blocker.transform, false);
                RectTransform rect = (RectTransform)area.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                area.AddComponent<RaycastBlocker>();
            }

            _blocker.SetActive(active);
        }

        private void LoadPrefs()
        {
            _store.Collapse = GetBool("collapse", false);
            _store.SetKindVisible(LogKind.Log, GetBool("showLog", true));
            _store.SetKindVisible(LogKind.Warning, GetBool("showWarning", true));
            _store.SetKindVisible(LogKind.Error, GetBool("showError", true));
            _store.Filter = PlayerPrefs.GetString(PrefsPrefix + "filter", string.Empty);
            ClearOnSceneLoad = GetBool("clearOnSceneLoad", false);
            ShowTime = GetBool("showTime", false);
            ShowScene = GetBool("showScene", false);
            ShowMemory = GetBool("showMemory", false);
            ShowFps = GetBool("showFps", false);
            ShowGraph = GetBool("showGraph", false);
            ShowClearOnSceneLoadButton = GetBool("button.clearOnSceneLoad", true);
            ShowTimeButton = GetBool("button.time", true);
            ShowSceneButton = GetBool("button.scene", true);
            ShowMemoryButton = GetBool("button.memory", true);
            ShowFpsButton = GetBool("button.fps", true);
            ShowSearch = GetBool("button.search", true);
            ShowCopyButton = GetBool("button.copy", true);
            ShowSaveButton = GetBool("button.save", true);
            Size = PlayerPrefs.GetFloat(PrefsPrefix + "size", DefaultSize);
        }

        private void SavePrefs()
        {
            SetBool("collapse", _store.Collapse);
            SetBool("showLog", _store.IsKindVisible(LogKind.Log));
            SetBool("showWarning", _store.IsKindVisible(LogKind.Warning));
            SetBool("showError", _store.IsKindVisible(LogKind.Error));
            PlayerPrefs.SetString(PrefsPrefix + "filter", _store.Filter);
            SetBool("clearOnSceneLoad", ClearOnSceneLoad);
            SetBool("showTime", ShowTime);
            SetBool("showScene", ShowScene);
            SetBool("showMemory", ShowMemory);
            SetBool("showFps", ShowFps);
            SetBool("showGraph", ShowGraph);
            SetBool("button.clearOnSceneLoad", ShowClearOnSceneLoadButton);
            SetBool("button.time", ShowTimeButton);
            SetBool("button.scene", ShowSceneButton);
            SetBool("button.memory", ShowMemoryButton);
            SetBool("button.fps", ShowFpsButton);
            SetBool("button.search", ShowSearch);
            SetBool("button.copy", ShowCopyButton);
            SetBool("button.save", ShowSaveButton);
            PlayerPrefs.SetFloat(PrefsPrefix + "size", _size);
            PlayerPrefs.Save();
        }

        private static bool GetBool(string key, bool fallback) => PlayerPrefs.GetInt(PrefsPrefix + key, fallback ? 1 : 0) == 1;

        private static void SetBool(string key, bool value) => PlayerPrefs.SetInt(PrefsPrefix + key, value ? 1 : 0);
    }
}
