using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Text;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using HuliacDev.Core;
using HuliacDev.Data;
using HuliacDev.Utils;
using R3;
using ZLogger;

namespace HuliacDev.UI
{
    /// <summary>
    /// 운영자가 ToggleOptions 키(기본 O)로 여는 옵션 패널. SystemCanvas 아래에 코드로 만들어짐.
    /// <para>
    /// 기본 Settings 탭은 열 때마다 Settings.json을 새로 읽어 값을 보여 주고, Save and restart를 누르면 파일에 저장한 뒤
    /// AutoRestartWatchdog.TryRequestRestart로 앱을 다시 켬. 설정을 읽는 매니저들이 시작할 때 한 번만 읽으므로 다시 켜야 모든 값이 적용됨.
    /// 감시가 꺼져 있거나 에디터면 다시 켜지 않고 다시 켜 달라는 안내만 보여 줌.
    /// </para>
    /// <para>
    /// 프로젝트는 GameManagerBase.ConfigureOptions를 override해 AddTab으로 탭을 더하거나 SettingsTab에 항목을 더함.
    /// 항목이 많은 탭은 OptionsTab.AddSubTab으로 서브 탭을 나누고, 탭이 많아 탭 줄을 넘으면 줄을 좌우로 끌거나 휠을 굴려 넘김.
    /// 프로젝트 항목은 setter가 바로 적용·저장을 맡으며 Settings.json 저장에 포함되지 않음.
    /// </para>
    /// </summary>
    public sealed class OptionsPanel : MonoBehaviour
    {
        /// <summary>기본 탭 이름.</summary>
        public const string SettingsTabTitle = "Settings";

        /// <summary>저장 뒤 재시작을 요청할 때 남기는 사유. ApiManagerBase 종료 로그에 "end (options saved)"로 남음.</summary>
        internal const string RestartReason = "options saved";

        /// <summary>패널에서 고를 수 있는 응답 없음 판정 시간의 최대값(초). 감시 쪽 상한은 없으며 10분이면 현장 점검에 충분함.</summary>
        private const float MaxHangRestartSeconds = 600f;

        private const string IdleMessage = "Saved to Settings.json and applied after the app restarts.";
        private const string LoadingMessage = "Reading Settings.json...";
        private const string LoadFailedMessage = "Could not read Settings.json. Fix the file, then restart the app.";
        private const string SavingMessage = "Saving...";
        private const string SaveFailedMessage = "Could not save Settings.json. See the log.";
        private const string RestartingMessage = "Saved. Restarting the app...";
        private const string RestartManuallyMessage = "Saved. Restart the app to apply.";
        private const string ClosingMessage = "The app is closing, so settings cannot be saved now.";

        private readonly List<TabEntry> _tabs = new List<TabEntry>();
        private readonly Subject<bool> _openChanged = new Subject<bool>();
        private ILogger<OptionsPanel> _logger;
        private string _settingsFileName;
        private GameObject _root;
        private RectTransform _tabBar;
        private RectTransform _content;
        private ScrollRect _scrollRect;
        private Text _statusText;
        private Button _saveButton;
        private OptionsTab _settingsFileSection;
        private Settings _editingSettings;
        private CancellationTokenSource _loadCts;
        private JsonStorageLocation _settingsLocation;
        private int _activeTabIndex;
        private bool _isOpen;
        private bool _isSaving;
        private bool _hasShownCursor;

        /// <summary>
        /// 기본 Settings 탭에서 프로젝트가 항목을 더하는 곳. Settings.json 기본 항목 아래에 보이며, 저장 버튼과 상관없이 setter가 바로 불림.
        /// </summary>
        public OptionsTab SettingsTab { get; private set; }

        /// <summary>패널이 열려 있는지.</summary>
        public bool IsOpen => _isOpen;

        /// <summary>
        /// 패널이 열리면 true, 닫히면 false를 알림. 프로젝트 탭이 열 때 값을 새로 읽거나 닫을 때 저장 안 한 값을 버리는 데 씀.
        /// true는 항목을 그리기 전에 알리므로 이때 바꾼 값이 바로 화면에 보임. false는 적던 입력 칸의 setter까지 불린 뒤에 알리므로
        /// 이때 버린 값이 다시 적용되지 않음. true 알림 안에서 Close를 부르면 패널이 열리지 않음(권한 확인 등).
        /// 이때 뒤에 구독한 쪽은 false를 true보다 먼저 받으므로, 구독이 여럿이면 열려 있는지는 알림 값 대신 IsOpen으로 확인할 것.
        /// 열린 채로 패널이 파괴되면 false 없이 스트림이 끝남.
        /// </summary>
        public Observable<bool> OpenChanged => _openChanged;

        /// <summary>테스트가 읽은 값을 고치거나 확인할 때 쓰는, 편집 중인 Settings.json 사본. 읽기 전이나 읽기에 실패하면 null.</summary>
        internal Settings EditingSettings => _editingSettings;

        /// <summary>
        /// parent 아래에 닫힌 패널을 만듦. 패널 컴포넌트는 늘 켜진 오브젝트에 두고 화면(Root)만 켜고 끔.
        /// 처음부터 꺼진 오브젝트는 파괴될 때 OnDestroy가 불리지 않아 파괴 토큰과 정리가 동작하지 않기 때문임.
        /// </summary>
        internal static OptionsPanel Create(Transform parent, ILogger<OptionsPanel> logger, string settingsFileName = AppSettingsProvider.SettingsFileName,
            JsonStorageLocation settingsLocation = JsonStorageLocation.StreamingAssets)
        {
            RectTransform rect = OptionsUi.CreateRect("OptionsPanel", parent);
            OptionsUi.Stretch(rect);

            OptionsPanel panel = rect.gameObject.AddComponent<OptionsPanel>();
            panel._logger = logger;
            panel._settingsFileName = settingsFileName;
            panel._settingsLocation = settingsLocation;
            panel.Build();
            return panel;
        }

        /// <summary>
        /// 탭을 더하고 돌려줌. 탭 버튼은 더한 순서대로 Settings 탭 오른쪽에 붙고, 줄 너비를 넘으면 줄을 좌우로 넘겨 고름.
        /// </summary>
        public OptionsTab AddTab(string title)
        {
            if (string.IsNullOrEmpty(title)) throw new ArgumentException("title must not be empty.", nameof(title));

            RectTransform page = CreatePage(title);
            OptionsTab tab = new OptionsTab(title, page, _logger, _scrollRect);
            TabEntry entry = _tabs[_tabs.Count - 1];
            entry.Tab = tab;
            tab.SetSelected(_tabs.Count - 1 == _activeTabIndex);
            return tab;
        }

        /// <summary>
        /// 열려 있으면 닫고 닫혀 있으면 엶.
        /// </summary>
        public void Toggle()
        {
            if (_isOpen)
            {
                Close();
            }
            else
            {
                Open();
            }
        }

        /// <summary>
        /// 패널을 엶. 마우스로 조작할 수 있게 커서를 보이고, 마지막에 보던 탭을 다시 그리며 Settings.json을 새로 읽음.
        /// </summary>
        public void Open()
        {
            if (_isOpen) return;

            _isOpen = true;
            // 항목이 보이기(미리보기 getter, SelectTab의 다시 그리기) 전에 알려, 구독한 쪽이 새로 읽은 값으로 처음부터 그려지게 함.
            _openChanged.OnNext(true);
            // 구독한 쪽이 알림 안에서 Close를 불렀으면 열지 않음. 이어서 켜면 화면은 보이는데 닫힌 상태라 닫기 버튼이 듣지 않음.
            if (!_isOpen) return;

            _root.SetActive(true);

            if (!Cursor.visible)
            {
                Cursor.visible = true;
                _hasShownCursor = true;
            }

            if (!EventSystem.current && _logger != null)
            {
                _logger.ZLogWarning($"[OptionsPanel] No EventSystem in the scene, so the options panel cannot be clicked. Add an EventSystem to the scene.");
            }

            SelectTab(_activeTabIndex);

            // 저장 중에 닫았다 다시 열면 파일을 다시 읽지 않고 저장 중인 값을 그대로 보임. 읽기와 저장이 겹쳐 저장 전 값을 보이거나,
            // 그 화면에서 다시 저장해 첫 저장의 변경을 잃지 않게 하기 위함. 앱이 끝나는 중(재시작 요청 뒤)에도 안내 글자를 그대로 둠.
            if (!_isSaving && !QuitReason.IsQuitRequested)
            {
                StartLoadingSettingsFile();
            }
            else
            {
                RefreshSaveButton();

                // 읽은 값 없이 종료 중에 열면 왜 비어 있고 저장이 막혔는지 알림. 저장·재시작 안내가 떠 있을 때는 그대로 둠.
                if (QuitReason.IsQuitRequested && _editingSettings == null)
                {
                    ShowStatus(ClosingMessage);
                }
            }

            if (_logger != null) _logger.ZLogInformation($"[OptionsPanel] Options panel opened.");
        }

        /// <summary>
        /// 패널의 숫자 입력 칸에 글자를 적는 중인지 여부. 적는 중에는 토글 키(기본 O)가 패널을 닫지 않게 하는 데 씀.
        /// </summary>
        internal bool IsEditingText
        {
            get
            {
                if (!_isOpen) return false;

                EventSystem eventSystem = EventSystem.current;
                if (!eventSystem) return false;

                GameObject selected = eventSystem.currentSelectedGameObject;
                return selected && selected.transform.IsChildOf(transform)
                    && selected.TryGetComponent(out InputField field) && field.isFocused;
            }
        }

        /// <summary>
        /// 패널을 닫음. 저장하지 않은 Settings 탭 변경은 버리고(다음에 열 때 파일을 다시 읽음), 열 때 보이게 한 커서는 다시 숨김.
        /// </summary>
        public void Close()
        {
            if (!_isOpen) return;

            _isOpen = false;
            CancelLoading();
            // 화면을 끌 때 적던 입력 칸이 적용(setter)되므로, 닫힘은 그 뒤에 알림.
            _root.SetActive(false);
            RestoreCursor();
            _openChanged.OnNext(false);

            if (_logger != null) _logger.ZLogInformation($"[OptionsPanel] Options panel closed.");
        }

        /// <summary>
        /// 편집할 사본의 미지정 값을 실제로 쓰이는 기본값으로 바꿈. 화면에 실제 적용되는 값을 보여 주고,
        /// 저장한 파일에도 -1 같은 표시값 대신 같은 동작을 하는 값이 적히게 함(포커스 복구 시간, 자동 재시작 시간).
        /// </summary>
        internal static void ApplyEffectiveDefaults(Settings settings)
        {
            settings.focusRestoreDelay = FocusRestoreSchedule.ResolveSeconds(settings.focusRestoreDelay, FocusRestoreSchedule.DefaultDelaySeconds);
            settings.focusRestoreRetryInterval = FocusRestoreSchedule.ResolveSeconds(settings.focusRestoreRetryInterval, FocusRestoreSchedule.DefaultRetryIntervalSeconds);

            if (settings.autoRestart == null)
            {
                settings.autoRestart = new AutoRestartSetting();
            }

            settings.autoRestart.hangRestartSeconds = AutoRestartPolicy.ResolveHangRestartSeconds(settings.autoRestart.hangRestartSeconds);
            settings.autoRestart.restartDelaySeconds = AutoRestartPolicy.ResolveRestartDelaySeconds(settings.autoRestart.restartDelaySeconds);

            if (settings.sounds == null)
            {
                settings.sounds = Array.Empty<SoundSetting>();
            }
        }

        /// <summary>
        /// Settings.json을 새로 읽어 Settings 탭의 기본 항목을 다시 만듦. 읽기에 실패하면 항목 없이 안내를 보여 주고 저장을 막아,
        /// 형식 오류가 있는 파일을 기본값으로 덮어쓰지 않게 함.
        /// </summary>
        internal async UniTask<bool> ReloadSettingsFileAsync(CancellationToken cancellationToken)
        {
            _editingSettings = null;
            _settingsFileSection.Clear();
            RefreshSaveButton();
            ShowStatus(LoadingMessage);

            (bool isSuccess, Settings data) result = await JsonLoader.TryLoadAsync<Settings>(_settingsFileName, _settingsLocation, cancellationToken, _logger);
            await UniTask.SwitchToMainThread(cancellationToken);

            if (!result.isSuccess)
            {
                ShowStatus(LoadFailedMessage);
                if (_logger != null) _logger.ZLogWarning($"[OptionsPanel] Could not read {_settingsFileName}, so saving from the options panel is disabled.");
                return false;
            }

            ApplyEffectiveDefaults(result.data);
            _editingSettings = result.data;
            BuildSettingsFileItems(result.data);
            RefreshSaveButton();
            ShowStatus(IdleMessage);
            return true;
        }

        /// <summary>
        /// 편집 중인 사본을 Settings.json에 저장하고 성공 여부를 돌려줌. 읽은 사본이 없으면 저장하지 않음.
        /// 파일 전체를 다시 쓰므로 Settings 클래스에 없는 키는 지워지고, 생략했던 키는 지금 값으로 적힘.
        /// </summary>
        internal async UniTask<bool> SaveSettingsFileAsync(CancellationToken cancellationToken)
        {
            Settings settings = _editingSettings;
            if (settings == null) return false;

            bool isSaved = await JsonLoader.SaveAsync(_settingsFileName, settings, _settingsLocation, cancellationToken, _logger);
            await UniTask.SwitchToMainThread(cancellationToken);

            if (isSaved && _logger != null) _logger.ZLogInformation($"[OptionsPanel] Saved {_settingsFileName} from the options panel.");
            return isSaved;
        }

        /// <summary>
        /// 파괴될 때 진행 중인 읽기를 멈추고 열림 알림을 끝내며, 열려 있었으면 커서를 원래대로 돌림.
        /// </summary>
        private void OnDestroy()
        {
            CancelLoading();
            _openChanged.Dispose();

            if (_isOpen)
            {
                RestoreCursor();
            }
        }

        /// <summary>
        /// 어두운 배경, 창, 탭 줄, 스크롤 영역, 아래 줄(상태·저장·닫기)과 Settings 탭을 만들고 닫힌 상태로 둠.
        /// </summary>
        private void Build()
        {
            RectTransform root = OptionsUi.CreateRect("Root", transform);
            OptionsUi.Stretch(root);
            // 패널 뒤의 전시 화면이 눌리지 않도록 보이는 어두운 배경이 입력을 받음.
            OptionsUi.AddImage(root, OptionsUi.DimColor, true);
            _root = root.gameObject;

            RectTransform window = OptionsUi.CreateRect("Window", root);
            window.anchorMin = new Vector2(0.5f, 0.5f);
            window.anchorMax = new Vector2(0.5f, 0.5f);
            window.sizeDelta = new Vector2(1100f, 860f);
            OptionsUi.AddImage(window, OptionsUi.WindowColor, false);
            OptionsUi.AddVerticalLayout(window, 24, 16f);

            _tabBar = OptionsUi.CreateTabStrip("Tabs", window, 56f, out GameObject _, out ScrollRect _);

            _content = OptionsUi.CreateScrollView(window, out _scrollRect);

            BuildFooter(window);
            BuildSettingsTab();

            _root.SetActive(false);
        }

        /// <summary>
        /// 아래 줄에 상태 글자, 저장 버튼, 닫기 버튼을 만듦.
        /// </summary>
        private void BuildFooter(RectTransform window)
        {
            RectTransform footer = OptionsUi.CreateRect("Footer", window);
            OptionsUi.AddLayout(footer, 0f, 60f);
            OptionsUi.AddHorizontalLayout(footer, 12f, TextAnchor.MiddleLeft);

            RectTransform status = OptionsUi.CreateRect("Status", footer);
            OptionsUi.AddLayout(status, 0f, 60f, 1f);
            _statusText = OptionsUi.AddText(status, IdleMessage, 20, TextAnchor.MiddleLeft, OptionsUi.MutedTextColor);

            _saveButton = OptionsUi.CreateButton("Save", footer, "Save and restart", 24, OnSaveClicked);
            OptionsUi.AddLayout((RectTransform)_saveButton.transform, 280f, 52f);

            Button close = OptionsUi.CreateButton("Close", footer, "Close", 24, Close);
            OptionsUi.AddLayout((RectTransform)close.transform, 160f, 52f);
        }

        /// <summary>
        /// Settings 탭을 만듦. 파일에서 만드는 기본 항목 칸과 프로젝트가 더하는 항목 칸을 나눠, 파일을 다시 읽어도 프로젝트 항목은 남게 함.
        /// </summary>
        private void BuildSettingsTab()
        {
            RectTransform page = CreatePage(SettingsTabTitle);

            RectTransform fileSection = OptionsUi.CreateRect("Settings.json", page);
            OptionsUi.AddVerticalLayout(fileSection, 0, 8f);

            RectTransform projectSection = OptionsUi.CreateRect("Project", page);
            OptionsUi.AddVerticalLayout(projectSection, 0, 8f);

            _settingsFileSection = new OptionsTab(SettingsTabTitle, fileSection, _logger);
            SettingsTab = new OptionsTab(SettingsTabTitle, projectSection, _logger);
            _tabs[0].Tab = SettingsTab;
        }

        /// <summary>
        /// 탭 버튼과 내용 페이지를 만들고 탭 목록에 넣은 뒤 페이지를 돌려줌. 탭의 OptionsTab은 부르는 쪽이 채움.
        /// </summary>
        private RectTransform CreatePage(string title)
        {
            int index = _tabs.Count;

            Button button = OptionsUi.CreateButton("Tab", _tabBar, title, 24, () => SelectTab(index));
            OptionsUi.AddLayout((RectTransform)button.transform, 220f, 52f);

            RectTransform page = OptionsUi.CreateRect(title, _content);
            OptionsUi.AddVerticalLayout(page, 0, 8f);
            page.gameObject.SetActive(index == _activeTabIndex);

            _tabs.Add(new TabEntry(page.gameObject, (Image)button.targetGraphic));
            return page;
        }

        /// <summary>
        /// 고른 탭의 페이지만 보이고 그 항목을 다시 그림. 저장 버튼과 상태 글자는 Settings 탭에서만 보임.
        /// </summary>
        private void SelectTab(int index)
        {
            _activeTabIndex = index;

            for (int i = 0; i < _tabs.Count; i++)
            {
                bool isActive = i == index;
                _tabs[i].Page.SetActive(isActive);
                _tabs[i].ButtonImage.color = isActive ? OptionsUi.ActiveTabColor : OptionsUi.ButtonColor;

                if (_tabs[i].Tab != null)
                {
                    _tabs[i].Tab.SetSelected(isActive);
                }
            }

            bool isSettingsTab = index == 0;
            _saveButton.gameObject.SetActive(isSettingsTab);
            // 오브젝트는 켜 둠. 늘어나는 빈칸 역할을 하므로 끄면 닫기 버튼이 왼쪽으로 붙음.
            _statusText.enabled = isSettingsTab;

            if (isSettingsTab)
            {
                _settingsFileSection.Refresh();
            }

            OptionsTab tab = _tabs[index].Tab;
            if (tab != null)
            {
                tab.Refresh();
            }

            _scrollRect.verticalNormalizedPosition = 1f;
        }

        /// <summary>
        /// Settings.json 값을 조절하는 기본 항목을 만듦. 항목은 읽은 사본(settings)을 바꾸고, 저장 버튼을 눌러야 파일에 쓰임.
        /// Settings에 키를 더하면 여기에도 항목을 더함(글꼴 주소는 패널에서 바꾸지 않음).
        /// </summary>
        private void BuildSettingsFileItems(Settings settings)
        {
            OptionsTab tab = _settingsFileSection;

            tab.AddToggle("useInactivityTimer", () => settings.useInactivityTimer, value => settings.useInactivityTimer = value);
            tab.AddStepper("resetTime (s)", 0f, 3600f, 5f, () => settings.resetTime, value => settings.resetTime = value);
            tab.AddStepper("targetFrameRate (0 = VSync)", 0f, 240f, 5f, () => settings.targetFrameRate, value => settings.targetFrameRate = Mathf.RoundToInt(value));
            tab.AddStepper("focusRestoreDelay (s)", FocusRestoreSchedule.MinIntervalSeconds, 60f, 1f,
                () => settings.focusRestoreDelay, value => settings.focusRestoreDelay = value);
            tab.AddStepper("focusRestoreRetryInterval (s)", FocusRestoreSchedule.MinIntervalSeconds, 60f, 1f,
                () => settings.focusRestoreRetryInterval, value => settings.focusRestoreRetryInterval = value);
            tab.AddToggle("alwaysOnTop", () => settings.alwaysOnTop, value => settings.alwaysOnTop = value);
            tab.AddToggle("useHardwareDecoding", () => settings.useHardwareDecoding, value => settings.useHardwareDecoding = value);

            AutoRestartSetting autoRestart = settings.autoRestart;
            tab.AddToggle("autoRestart.enabled", () => autoRestart.enabled, value => autoRestart.enabled = value);
            // 0(끔)과 최소값 10초 이상만 의미가 있으므로 10초 간격으로 바꿈.
            tab.AddStepper("autoRestart.hangRestartSeconds (0 = off)", 0f, MaxHangRestartSeconds, AutoRestartPolicy.MinHangRestartSeconds,
                () => autoRestart.hangRestartSeconds, value => autoRestart.hangRestartSeconds = value);
            tab.AddStepper("autoRestart.restartDelaySeconds", AutoRestartPolicy.MinRestartDelaySeconds, AutoRestartPolicy.MaxRestartDelaySeconds, 1f,
                () => autoRestart.restartDelaySeconds, value => autoRestart.restartDelaySeconds = value);

            SoundSetting[] sounds = settings.sounds;
            for (int i = 0; i < sounds.Length; i++)
            {
                SoundSetting sound = sounds[i];
                if (sound == null) continue;

                tab.AddSlider(ZString.Concat("sounds[", sound.key, "].volume"), 0f, 1f, () => sound.volume, value => sound.volume = value);
            }

            // 글꼴 주소는 패널에서 바꾸지 않고 지금 파일에 적힌 값을 확인만 하게 함.
            FontSetting[] fonts = settings.fonts;
            if (fonts != null)
            {
                for (int i = 0; i < fonts.Length; i++)
                {
                    FontSetting font = fonts[i];
                    if (font == null) continue;

                    tab.AddText(ZString.Concat("fonts[", font.key, "]"), () => font.address);
                }
            }

            // 서버 로그 주소는 StreamingAssets를 열지 않고 고치게 글자 칸으로 둠. 뒤에 상태 글자를 바로 붙여 보내므로 앞뒤 공백은 지움.
            tab.AddInput("apiUrl", () => settings.apiUrl ?? string.Empty, value => settings.apiUrl = value.Trim());
        }

        /// <summary>
        /// 저장 버튼을 누르면 저장과 재시작 요청을 시작함.
        /// </summary>
        private void OnSaveClicked()
        {
            SaveAndRestartAsync().Forget();
        }

        /// <summary>
        /// Settings.json에 저장하고, 성공하면 자동 재시작 감시에 재시작을 요청함. 감시가 지켜보지 않으면(감시 꺼짐, 에디터)
        /// 앱을 끄지 않고 다시 켜 달라는 안내만 보여 줌. 저장 중에는 버튼을 막아 두 번 저장하지 않게 함.
        /// </summary>
        private async UniTaskVoid SaveAndRestartAsync()
        {
            if (_isSaving || QuitReason.IsQuitRequested || _editingSettings == null) return;

            _isSaving = true;
            RefreshSaveButton();
            ShowStatus(SavingMessage);

            try
            {
                bool isSaved = await SaveSettingsFileAsync(this.GetCancellationTokenOnDestroy());
                if (!isSaved)
                {
                    ShowStatus(SaveFailedMessage);
                    return;
                }

                if (AutoRestartWatchdog.TryRequestRestart(RestartReason))
                {
                    // 앱이 끝나기까지(종료 로그 전송 등) 잠깐 살아 있는 동안은 QuitReason.IsQuitRequested로 저장 버튼이 막혀 있음.
                    ShowStatus(RestartingMessage);
                    return;
                }

                ShowStatus(RestartManuallyMessage);
                if (_logger != null) _logger.ZLogInformation($"[OptionsPanel] Auto restart is not watching, so the app was not restarted. Restart it to apply the saved settings.");
            }
            catch (OperationCanceledException)
            {
                // 패널이 파괴되어 저장을 멈춤. 기존 파일은 그대로 남음.
            }
            finally
            {
                _isSaving = false;

                if (this)
                {
                    RefreshSaveButton();
                }
            }
        }

        /// <summary>
        /// 읽은 사본이 있고 저장 중이 아니며 앱이 끝나는 중이 아닐 때만 저장 버튼을 누를 수 있게 함.
        /// 재시작을 요청한 뒤 다시 저장하면 TryRequestRestart가 거절해 잘못된 안내가 나오므로 막음. 프로젝트가 종료를 취소하면
        /// (QuitReason.Clear) 패널을 닫았다 다시 열 때 풀림.
        /// </summary>
        private void RefreshSaveButton()
        {
            _saveButton.interactable = _editingSettings != null && !_isSaving && !QuitReason.IsQuitRequested;
        }

        /// <summary>
        /// 아래 줄 상태 글자를 바꿈.
        /// </summary>
        private void ShowStatus(string message)
        {
            _statusText.text = message;
        }

        /// <summary>
        /// 이전 읽기를 멈추고 Settings.json 읽기를 새로 시작함. 패널이 파괴되거나 닫히면 함께 멈춤.
        /// </summary>
        private void StartLoadingSettingsFile()
        {
            CancelLoading();
            _loadCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            LoadSettingsFileAsync(_loadCts).Forget();
        }

        /// <summary>
        /// Settings.json을 읽고, 끝나면 필드가 아직 자기 CTS일 때만 정리함.
        /// </summary>
        private async UniTaskVoid LoadSettingsFileAsync(CancellationTokenSource cts)
        {
            try
            {
                await ReloadSettingsFileAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                // 패널을 닫았거나 파괴되어 읽기를 멈춤.
            }
            finally
            {
                if (_loadCts == cts)
                {
                    _loadCts.Dispose();
                    _loadCts = null;
                }
            }
        }

        /// <summary>
        /// 진행 중인 읽기를 멈춤. Cancel이 finally를 동기로 실행해 필드를 비울 수 있으므로 지역 변수로 옮긴 뒤 취소함.
        /// </summary>
        private void CancelLoading()
        {
            CancellationTokenSource cts = _loadCts;
            if (cts == null) return;

            _loadCts = null;
            cts.Cancel();
            cts.Dispose();
        }

        /// <summary>
        /// 열 때 패널이 보이게 한 커서만 다시 숨김. 원래 보이던 커서는 그대로 둠.
        /// </summary>
        private void RestoreCursor()
        {
            if (!_hasShownCursor) return;

            _hasShownCursor = false;
            Cursor.visible = false;
        }

        /// <summary>
        /// 탭 하나의 페이지, 탭 버튼 배경, 항목을 더하는 OptionsTab.
        /// </summary>
        private sealed class TabEntry
        {
            public readonly GameObject Page;
            public readonly Image ButtonImage;
            public OptionsTab Tab;

            /// <summary>
            /// 페이지와 탭 버튼 배경으로 구성함. Tab은 만든 쪽이 채움.
            /// </summary>
            public TabEntry(GameObject page, Image buttonImage)
            {
                Page = page;
                ButtonImage = buttonImage;
            }
        }
    }
}
