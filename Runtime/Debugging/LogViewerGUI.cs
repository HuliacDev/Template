using System;
using System.Globalization;
using UnityEngine;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// <see cref="LogViewer"/> 의 화면. 위에 도구 모음, 가운데 로그 목록(보이는 줄만 그림), 아래에 고른 로그의 스택 추적 또는 그래프,
    /// 맨 아래에 고른 로그의 시각·장면·메모리·FPS를 그림. 정보 화면에서는 시스템 정보와 도구 모음 버튼 표시, 글자 크기를 정함.
    /// LogViewer가 화면을 띄울 때만 켜므로 닫아 둔 동안에는 OnGUI가 불리지 않음. 열어 둔 동안의 할당은 보이는 줄의 숫자 글자 정도임.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LogViewer))]
    public sealed class LogViewerGUI : MonoBehaviour
    {
        /// <summary>DebugGui.SetEditing에 쓰는 이 화면의 비트.</summary>
        internal const int EditingBit = 1;

        private const string SearchControlName = "HuliacDev.LogViewer.Search";
        // 그래프에서 로그 한 칸의 폭. 좁으면 손가락·마우스로 원하는 칸을 누르기 어려워 12px로 둠.
        private const float GraphColumnWidth = 12f;
        private const float GraphPointSize = 4f;
        private const float GraphRedrawInterval = 0.1f;
        private const int CachedNumberCount = 1000;

        // 묶어 보기 개수처럼 자주 그리는 작은 정수의 글자. 처음 쓸 때 만들어 다시 씀.
        private static readonly string[] NumberCache = new string[CachedNumberCount];

        private static readonly ToolItem[] LeftItems =
        {
            ToolItem.Clear, ToolItem.Collapse, ToolItem.ClearOnLoad, ToolItem.Time, ToolItem.Scene, ToolItem.Memory,
            ToolItem.Fps, ToolItem.Graph, ToolItem.Search, ToolItem.Copy, ToolItem.Save, ToolItem.Info
        };

        // 도구 모음 버튼 폭. 앞은 LeftItems 자리, 뒤 세 칸은 로그·경고·오류 거르기 버튼.
        // FPS·시간·개수 글자에 따라 폭이 조금씩 바뀌어 줄 나눔이 깜빡이지 않게, 글자 크기가 같은 동안은 늘기만 함.
        private readonly float[] _toolWidths = new float[LeftItems.Length + 3];

        // 정보 화면 줄 이름. 값은 _infoValues의 같은 자리.
        private static readonly string[] InfoLabels =
        {
            "App", "Build", "Device", "Graphics", "Screen", "System memory", "Log memory", "GC memory", "OS", "Date", "Started",
            "Running", "FPS", "Scene", "User", "Unity"
        };

        private readonly string[] _infoValues = new string[InfoLabels.Length];
        private readonly GUIContent _content = new GUIContent();
        private readonly string[] _countTexts = new string[3];
        private readonly int[] _shownCounts = { -1, -1, -1 };
        private readonly GUIContent _stackContent = new GUIContent();
        private readonly GUIContent _conditionContent = new GUIContent();
        private LogViewer _viewer;
        private DebugGuiSkin _skin;
        private GUIStyle _rowText;
        // 그래프 점을 미리 그려 둔 텍스처. 점마다 GUI.DrawTexture를 부르면 로그가 화면 폭만큼 쌓였을 때 FPS가 크게 떨어지므로
        // 로그·스크롤·고른 로그·크기가 바뀔 때만 다시 그리고, 화면에는 한 번만 그림.
        private Texture2D _graphTexture;
        private Color32[] _graphPixels;
        private GUIStyle _wrapRowText;
        private GUIStyle _columnText;
        private GUIStyle _countBadge;
        private GUIStyle _infoKey;
        private GUIStyle _infoValue;
        private GUIStyle _infoHeading;
        private GUIStyle _fpsLabel;
        private GUIStyle _memoryLabel;
        private GUIStyle _iconButton;
        private GUIStyle _iconActiveButton;
        // 도구 모음 버튼: 아이콘을 위에, 글자를 아래 가운데에 둠.
        private GUIStyle _topButton;
        private GUIStyle _topActiveButton;
        private LogEntry _selected;
        private LogEntry _detailEntry;
        private LogSample _detailSample;
        private string _detailText = string.Empty;
        private string _graphMaxFpsText = string.Empty;
        private string _graphMaxMemoryText = string.Empty;
        private string _graphMinFpsText = string.Empty;
        private string _graphMinMemoryText = string.Empty;
        private string _graphAvgFpsText = string.Empty;
        private string _graphAvgMemoryText = string.Empty;
        private string _sizeText = string.Empty;
        private Vector2 _listScroll;
        private Vector2 _stackScroll;
        private Vector2 _graphScroll;
        private Vector2 _infoScroll;
        private Rect _searchRect;
        private float _skinSize;
        private float _rowHeight;
        private float _lastRowHeight;
        private float _iconSize;
        private float _infoKeyWidth;
        private float _stackHeight;
        private float _stackWidth;
        private float _infoRefreshTime;
        private float _graphRedrawTime;
        private int _lastVisibleCount;
        private int _graphVersion = -1;
        private int _graphScrollPx = -1;
        private int _graphSelected = -2;
        private int _legendVersion = -1;
        private int _selectedSample = -1;
        private bool _showInfo;
        private bool _stickToBottom = true;

        private enum ToolItem
        {
            Clear,
            Collapse,
            ClearOnLoad,
            Time,
            Scene,
            Memory,
            Fps,
            Graph,
            Search,
            Copy,
            Save,
            Info
        }

        private void Awake()
        {
            _viewer = GetComponent<LogViewer>();
        }

        private void OnDisable()
        {
            DebugGui.SetEditing(EditingBit, false);
            if (GUI.GetNameOfFocusedControl() == SearchControlName) GUIUtility.keyboardControl = 0;
        }

        private void OnDestroy()
        {
            _skin?.Dispose();
            _skin = null;
            if (_graphTexture) Destroy(_graphTexture);
            _graphTexture = null;
        }

        private void OnGUI()
        {
            if (!_viewer || !_viewer.IsVisible) return;

            EnsureSkin();
            GUISkin previousSkin = GUI.skin;
            GUI.skin = _skin.Skin;
            int previousDepth = GUI.depth;
            GUI.depth = -1000;

            // 검색 칸 밖을 누르면 검색 칸에서 빠져나옴. 버튼이 누름 이벤트를 먼저 쓰기 전에 확인함.
            Event e = Event.current;
            if (e.type == EventType.MouseDown && GUI.GetNameOfFocusedControl() == SearchControlName &&
                !_searchRect.Contains(GUIUtility.GUIToScreenPoint(e.mousePosition)))
            {
                GUI.FocusControl(null);
            }

            Rect screen = new Rect(0f, 0f, Screen.width, Screen.height);
            GUI.DrawTexture(screen, _skin.BackgroundTexture);

            if (_showInfo) DrawInfo(screen);
            else DrawLogsView(screen);

            HandleFocus();

            // 화면 전체를 덮으므로, 어느 칸도 쓰지 않은 마우스 이벤트가 뒤의 런타임 인스펙터(IMGUI)로 넘어가지 않게 씀.
            EventType type = e.type;
            if (type == EventType.MouseDown || type == EventType.MouseUp || type == EventType.MouseDrag || type == EventType.ScrollWheel)
            {
                e.Use();
            }

            GUI.depth = previousDepth;
            GUI.skin = previousSkin;
        }

        /// <summary>글자 크기가 바뀌었으면 스킨을 다시 만듦.</summary>
        private void EnsureSkin()
        {
            float size = _viewer.Size;
            if (_skin != null && Mathf.Abs(_skinSize - size) < 0.01f) return;

            _skin?.Dispose();
            _skin = new DebugGuiSkin(size);
            _skinSize = size;
            _sizeText = "Size " + size.ToString("0", CultureInfo.InvariantCulture);
            _rowText = new GUIStyle(_skin.Label)
            {
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(_skin.Label.padding.left, 0, Mathf.RoundToInt(size * 0.2f), 0)
            };
            // 세로 화면에서 두 줄 높이로 그리는 로그 줄. 두 줄을 넘는 글은 잘리고, 고르면 아래 칸에 전체가 나옴.
            _wrapRowText = new GUIStyle(_rowText) { wordWrap = true, clipping = TextClipping.Clip };
            _columnText = new GUIStyle(_skin.Label) { alignment = TextAnchor.MiddleRight };
            _countBadge = new GUIStyle(_skin.Label)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { background = _skin.BarTexture, textColor = Color.white }
            };
            // 그래프 위·아래 줄의 글자를 점 색과 맞춰 범례를 겸함.
            _fpsLabel = new GUIStyle(_skin.Label) { normal = { textColor = DebugGui.FpsColor } };
            _memoryLabel = new GUIStyle(_skin.Label) { normal = { textColor = DebugGui.MemoryColor } };
            // 정보 화면은 이름 칸 폭을 맞춰 값이 같은 자리에서 시작하게 함. 왼쪽 여백은 DrawInfo가 한 번만 둠.
            _infoKey = new GUIStyle(_skin.Label) { padding = new RectOffset(0, 0, 0, 0), normal = { textColor = DebugGui.DimText } };
            _infoValue = new GUIStyle(_skin.Label) { padding = new RectOffset(0, 0, 0, 0), wordWrap = true, alignment = TextAnchor.MiddleLeft };
            _infoHeading = new GUIStyle(_skin.BoldLabel) { padding = new RectOffset(0, 0, 0, 0) };
            System.Array.Clear(_toolWidths, 0, _toolWidths.Length);
            _infoKeyWidth = 0f;
            for (int i = 0; i < InfoLabels.Length; i++)
            {
                _content.text = InfoLabels[i];
                _infoKeyWidth = Mathf.Max(_infoKeyWidth, _infoKey.CalcSize(_content).x);
            }

            _infoKeyWidth += size;
            _iconSize = Mathf.Round(size * 0.9f);
            int iconPadding = _skin.Button.padding.left + Mathf.RoundToInt(_iconSize + size * 0.25f);
            _iconButton = new GUIStyle(_skin.Button) { padding = new RectOffset(iconPadding, _skin.Button.padding.right, 0, 0) };
            _iconActiveButton = new GUIStyle(_skin.ActiveButton) { padding = new RectOffset(iconPadding, _skin.ActiveButton.padding.right, 0, 0) };
            int side = Mathf.RoundToInt(size * 0.2f);
            int bottom = Mathf.RoundToInt(size * 0.15f);
            _topButton = new GUIStyle(_skin.Button) { alignment = TextAnchor.LowerCenter, padding = new RectOffset(side, side, 0, bottom), clipping = TextClipping.Clip };
            _topActiveButton = new GUIStyle(_skin.ActiveButton) { alignment = TextAnchor.LowerCenter, padding = new RectOffset(side, side, 0, bottom), clipping = TextClipping.Clip };
            _stackWidth = -1f;
        }

        /// <summary>
        /// 적는 중이면 단축키가 무시되게 알리고, Enter·Esc로 검색 칸에서 빠져나오게 함.
        /// </summary>
        private void HandleFocus()
        {
            bool editing = GUI.GetNameOfFocusedControl() == SearchControlName;
            Event e = Event.current;
            if (editing && e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Escape))
            {
                GUI.FocusControl(null);
                editing = false;
                e.Use();
            }

            // 어느 글자 칸에도 적는 중이 아니면 Ctrl+C(macOS는 Cmd+C)로 고른 로그를 Copy 버튼처럼 복사함.
            // 고른 로그가 없으면 클립보드를 덮어쓰지 않음. IsEditingText는 SetEditing 전이라 다른 창(런타임 인스펙터)의 입력 칸만 반영함.
            // 에디터 Game 뷰는 Ctrl+C를 Copy 명령(ValidateCommand·ExecuteCommand)으로 보내기도 해 둘 다 받음.
            if (!editing && !_showInfo && _selected != null && !DebugGui.IsEditingText)
            {
                bool copyKey = e.type == EventType.KeyDown && e.keyCode == KeyCode.C && (e.control || e.command);
                bool copyCommand = (e.type == EventType.ValidateCommand || e.type == EventType.ExecuteCommand) && e.commandName == "Copy";
                if (copyKey || copyCommand)
                {
                    if (e.type != EventType.ValidateCommand) CopySelected();
                    e.Use();
                }
            }

            DebugGui.SetEditing(EditingBit, editing);
        }

        private void DrawLogsView(Rect screen)
        {
            float size = _skin.Size;
            float height = screen.height;
            // 세로 모니터처럼 버튼이 한 줄에 다 들어가지 않으면 도구 모음을 필요한 만큼 여러 줄로 감쌈.
            MeasureToolbar(size);
            int rows = LayoutToolbar(screen.width, size, false);
            // 세로 화면은 폭이 좁아 로그 글이 잘리므로 한 줄을 두 줄 높이로 감싸 보여 줌.
            _rowHeight = screen.height > screen.width ? size * 2f : size;
            Rect toolbar = new Rect(0f, 0f, screen.width, size * 2f * rows);
            Rect list = new Rect(0f, toolbar.yMax, screen.width, Mathf.Max(size, height * 0.75f - toolbar.yMax));
            Rect detail = new Rect(0f, list.yMax, screen.width, Mathf.Max(0f, height - list.yMax - size));
            Rect bottom = new Rect(0f, height - size, screen.width, size);

            DrawToolbar(toolbar);
            DrawList(list);
            if (_viewer.ShowGraph) DrawGraph(detail);
            else DrawStack(detail);
            DrawBottomBar(bottom);
        }

        // ---------- 도구 모음 ----------

        /// <summary>버튼 폭을 재어 _toolWidths에 넣음. 숨긴 버튼은 0, 보이는 버튼은 지금까지 잰 폭 중 큰 값.</summary>
        private void MeasureToolbar(float size)
        {
            for (int i = 0; i < LeftItems.Length; i++) _toolWidths[i] = StableWidth(_toolWidths[i], MeasureItem(LeftItems[i], size));
            for (int kind = 0; kind < 3; kind++)
            {
                int slot = LeftItems.Length + kind;
                _toolWidths[slot] = StableWidth(_toolWidths[slot], MeasureCount((LogKind)kind, size));
            }
        }

        private static float StableWidth(float previous, float measured) => measured <= 0f ? 0f : Mathf.Max(previous, measured);

        /// <summary>
        /// 왼쪽 버튼을 차례로 놓다가 줄이 넘치면 다음 줄로 감싸고, 거르기·Close 묶음은 마지막 줄 오른쪽 끝에 붙임(자리가 없으면 새 줄).
        /// 다 한 줄에 들어가면 예전처럼 한 줄. draw가 false면 줄 수만 셈. 버튼 하나가 화면보다 넓은 경우는 생각하지 않음.
        /// </summary>
        private int LayoutToolbar(float width, float size, bool draw)
        {
            float buttonHeight = size * 2f;
            float closeWidth = MeasureText("Close", size);
            float x = 0f;
            int row = 0;
            for (int i = 0; i < LeftItems.Length; i++)
            {
                float itemWidth = _toolWidths[i];
                if (itemWidth <= 0f) continue;

                if (x > 0f && x + itemWidth > width)
                {
                    row++;
                    x = 0f;
                }

                if (draw) DrawItem(LeftItems[i], new Rect(x, row * buttonHeight, itemWidth, buttonHeight));
                x += itemWidth;
            }

            float rightWidth = closeWidth;
            for (int kind = 0; kind < 3; kind++) rightWidth += _toolWidths[LeftItems.Length + kind];
            if (x > 0f && x + rightWidth > width) row++;
            if (!draw) return row + 1;

            float y = row * buttonHeight;
            x = Mathf.Max(0f, width - rightWidth);
            for (int kind = 0; kind < 3; kind++)
            {
                float countWidth = _toolWidths[LeftItems.Length + kind];
                DrawCountButton((LogKind)kind, new Rect(x, y, countWidth, buttonHeight));
                x += countWidth;
            }

            if (ToolButton(new Rect(x, y, closeWidth, buttonHeight), LogViewerIcon.Close, "Close", false)) _viewer.Hide();
            return row + 1;
        }

        private void DrawToolbar(Rect area)
        {
            GUI.DrawTexture(area, _skin.BarTexture);
            GUI.BeginGroup(area);
            LayoutToolbar(area.width, _skin.Size, true);
            GUI.EndGroup();
        }

        private float MeasureItem(ToolItem item, float size)
        {
            switch (item)
            {
                case ToolItem.Clear: return MeasureText("Clear", size);
                case ToolItem.Collapse: return MeasureText("Collapse", size);
                case ToolItem.ClearOnLoad: return _viewer.ShowClearOnSceneLoadButton ? MeasureText("Clear On Load", size) : 0f;
                case ToolItem.Time: return _viewer.ShowTimeButton ? MeasureText(_viewer.TimeText, size) : 0f;
                case ToolItem.Scene: return _viewer.ShowSceneButton ? MeasureText(_viewer.SceneName, size) : 0f;
                case ToolItem.Memory: return _viewer.ShowMemoryButton ? MeasureText(_viewer.MemoryText, size) : 0f;
                case ToolItem.Fps: return _viewer.ShowFpsButton ? MeasureText(_viewer.FpsText, size) : 0f;
                case ToolItem.Graph: return MeasureText("Graph", size);
                case ToolItem.Search: return _viewer.ShowSearch ? size * 9f : 0f;
                case ToolItem.Copy: return _viewer.ShowCopyButton ? MeasureText("Copy", size) : 0f;
                case ToolItem.Save: return _viewer.ShowSaveButton ? MeasureText("Save", size) : 0f;
                case ToolItem.Info: return MeasureText("Info", size);
                default: return 0f;
            }
        }

        private void DrawItem(ToolItem item, Rect rect)
        {
            LogStore store = _viewer.Store;
            switch (item)
            {
                case ToolItem.Clear:
                    if (ToolButton(rect, LogViewerIcon.Clear, "Clear", false))
                    {
                        store.Clear();
                        Select(null);
                        // 개수 글자가 짧아지므로 늘기만 하던 버튼 폭을 다시 잼.
                        System.Array.Clear(_toolWidths, 0, _toolWidths.Length);
                    }

                    break;
                case ToolItem.Collapse:
                    if (ToolButton(rect, LogViewerIcon.Collapse, "Collapse", store.Collapse))
                    {
                        store.Collapse = !store.Collapse;
                        if (store.Collapse && _selected != null) _selected = store.FindGroup(_selected);
                        ScrollToSelected();
                    }

                    break;
                case ToolItem.ClearOnLoad:
                    if (ToolButton(rect, LogViewerIcon.ClearOnLoad, "Clear On Load", _viewer.ClearOnSceneLoad)) _viewer.ClearOnSceneLoad = !_viewer.ClearOnSceneLoad;
                    break;
                case ToolItem.Time:
                    if (ToolButton(rect, LogViewerIcon.Time, _viewer.TimeText, _viewer.ShowTime)) _viewer.ShowTime = !_viewer.ShowTime;
                    break;
                case ToolItem.Scene:
                    if (ToolButton(rect, LogViewerIcon.Scene, _viewer.SceneName, _viewer.ShowScene)) _viewer.ShowScene = !_viewer.ShowScene;
                    break;
                case ToolItem.Memory:
                    if (ToolButton(rect, LogViewerIcon.Memory, _viewer.MemoryText, _viewer.ShowMemory)) _viewer.ShowMemory = !_viewer.ShowMemory;
                    break;
                case ToolItem.Fps:
                    if (ToolButton(rect, LogViewerIcon.Fps, _viewer.FpsText, _viewer.ShowFps)) _viewer.ShowFps = !_viewer.ShowFps;
                    break;
                case ToolItem.Graph:
                    if (ToolButton(rect, LogViewerIcon.Graph, "Graph", _viewer.ShowGraph)) _viewer.ShowGraph = !_viewer.ShowGraph;
                    break;
                case ToolItem.Search:
                    DrawSearch(rect);
                    break;
                case ToolItem.Copy:
                    if (ToolButton(rect, LogViewerIcon.Copy, "Copy", false)) CopySelected();
                    break;
                case ToolItem.Save:
                    if (ToolButton(rect, LogViewerIcon.Save, "Save", false)) _viewer.SaveToFile();
                    break;
                case ToolItem.Info:
                    if (ToolButton(rect, LogViewerIcon.Info, "Info", false))
                    {
                        _showInfo = true;
                        _infoRefreshTime = 0f;
                    }

                    break;
            }
        }

        private void DrawSearch(Rect rect)
        {
            Texture2D icon = LogViewerIcons.Get(LogViewerIcon.Search);
            float iconWidth = icon ? _iconSize + _skin.Size * 0.25f : 0f;
            if (icon) DrawIcon(icon, IconRect(new Rect(rect.x, rect.y, iconWidth + _skin.Button.padding.left, rect.height)), DebugGui.Text);

            Rect field = new Rect(rect.x + iconWidth + 2f, rect.y + rect.height * 0.2f, rect.width - iconWidth - 4f, rect.height * 0.6f);
            // 검색 칸에서 빠져나오는 판정(HandleFocus, 그룹 밖)에 쓰도록 화면 좌표로 남김.
            _searchRect = new Rect(GUIUtility.GUIToScreenPoint(field.position), field.size);

            LogStore store = _viewer.Store;
            EventType typeBefore = Event.current.type;
            int hotBefore = GUIUtility.hotControl;
            GUI.SetNextControlName(SearchControlName);
            string next = GUI.TextField(field, store.Filter);
            DebugGui.ReleaseDragIfCaptured(typeBefore, hotBefore);
            if (store.Filter.Length == 0 && GUI.GetNameOfFocusedControl() != SearchControlName)
            {
                GUI.Label(field, "Search", _skin.DimLabel);
            }

            if (!string.Equals(next, store.Filter, StringComparison.Ordinal))
            {
                store.Filter = next;
                ScrollToSelected();
            }
        }

        private float MeasureCount(LogKind kind, float size)
        {
            return MeasureText(GetCountText(kind), size);
        }

        private void DrawCountButton(LogKind kind, Rect rect)
        {
            LogStore store = _viewer.Store;
            bool visible = store.IsKindVisible(kind);
            if (ToolButton(rect, KindIcon(kind), GetCountText(kind), visible, KindColor(kind)))
            {
                store.SetKindVisible(kind, !visible);
                ScrollToSelected();
            }

            float mark = Mathf.Max(3f, rect.height * 0.1f);
            _skin.Fill(new Rect(rect.x + 1f, rect.yMax - mark - 1f, rect.width - 2f, mark), KindColor(kind));
        }

        /// <summary>종류별 개수 글자(아이콘이 종류를 나타내므로 숫자만). 개수가 바뀔 때만 새로 만들어, 1000개가 넘어도 매 이벤트 할당하지 않음.</summary>
        private string GetCountText(LogKind kind)
        {
            int index = (int)kind;
            int count = _viewer.Store.GetCount(kind);
            if (_countTexts[index] != null && _shownCounts[index] == count) return _countTexts[index];

            _countTexts[index] = GetNumberText(count);
            _shownCounts[index] = count;
            return _countTexts[index];
        }

        /// <summary>도구 모음 버튼의 폭. 아래 글자 폭에 맞추되 아이콘보다 좁지 않게 함.</summary>
        private float MeasureText(string text, float size)
        {
            _content.text = text;
            return Mathf.Max(size * 1.6f, _topButton.CalcSize(_content).x);
        }

        /// <summary>도구 모음 버튼. 아이콘을 위 가운데에, 글자를 아래에 둠. 켜진 토글이면 강조 색. 아이콘 파일이 없으면 그 자리를 비워 둠.</summary>
        private bool ToolButton(Rect rect, LogViewerIcon icon, string text, bool on)
        {
            return ToolButton(rect, icon, text, on, on ? Color.white : DebugGui.Text);
        }

        private bool ToolButton(Rect rect, LogViewerIcon icon, string text, bool on, Color tint)
        {
            Texture2D texture = LogViewerIcons.Get(icon);
            bool clicked = GUI.Button(rect, text, on ? _topActiveButton : _topButton);
            if (texture)
            {
                float iconSize = Mathf.Round(rect.height * 0.42f);
                DrawIcon(texture, new Rect(rect.x + (rect.width - iconSize) * 0.5f, rect.y + rect.height * 0.1f, iconSize, iconSize), tint);
            }

            return clicked;
        }

        /// <summary>버튼 왼쪽 아이콘 자리(검색 칸, 정보 화면 버튼).</summary>
        private Rect IconRect(Rect rect)
        {
            return new Rect(rect.x + _skin.Button.padding.left, rect.y + (rect.height - _iconSize) * 0.5f, _iconSize, _iconSize);
        }

        private static void DrawIcon(Texture2D texture, Rect rect, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;

            Color previous = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit);
            GUI.color = previous;
        }

        /// <summary>그래프 위·아래 줄. FPS는 초록, 메모리는 파랑으로 점 색과 같게 쓰고, 오른쪽 끝 x를 돌려줌.</summary>
        private float DrawGraphLegend(float x, float y, string fpsText, string memoryText)
        {
            _content.text = fpsText;
            float fpsWidth = _fpsLabel.CalcSize(_content).x;
            GUI.Label(new Rect(x, y, fpsWidth, _skin.Size), fpsText, _fpsLabel);
            _content.text = memoryText;
            float memoryX = x + fpsWidth + _skin.Size;
            float memoryWidth = _memoryLabel.CalcSize(_content).x;
            GUI.Label(new Rect(memoryX, y, memoryWidth, _skin.Size), memoryText, _memoryLabel);
            return memoryX + memoryWidth;
        }

        private static LogViewerIcon KindIcon(LogKind kind)
        {
            switch (kind)
            {
                case LogKind.Warning: return LogViewerIcon.Warning;
                case LogKind.Error: return LogViewerIcon.Error;
                default: return LogViewerIcon.Log;
            }
        }

        private void CopySelected()
        {
            GUIUtility.systemCopyBuffer = _selected == null
                ? "No log selected"
                : _selected.Condition + Environment.NewLine + Environment.NewLine + _selected.StackTrace;
        }

        // ---------- 로그 목록 ----------

        private void DrawList(Rect area)
        {
            LogStore store = _viewer.Store;
            System.Collections.Generic.IReadOnlyList<LogEntry> logs = store.Visible;
            float size = _rowHeight;
            float contentHeight = logs.Count * size;
            float barWidth = contentHeight > area.height ? _skin.Skin.verticalScrollbar.fixedWidth : 0f;
            float width = area.width - barWidth;
            float maxScroll = Mathf.Max(0f, contentHeight - area.height);

            // 맨 아래를 보고 있었으면 새 로그가 들어와도 맨 아래를 따라감.
            if (Event.current.type == EventType.Layout)
            {
                // 가로↔세로로 줄 높이가 바뀌어도 맨 아래를 계속 따라감.
                if ((logs.Count != _lastVisibleCount || !Mathf.Approximately(size, _lastRowHeight)) && _stickToBottom) _listScroll.y = maxScroll;
                _lastVisibleCount = logs.Count;
                _lastRowHeight = size;
            }

            DebugGui.HandleDragScroll(area, GetInstanceID() ^ 0x2, ref _listScroll, false, true);
            _listScroll = GUI.BeginScrollView(area, _listScroll, new Rect(0f, 0f, width, contentHeight), false, false);
            _listScroll.y = Mathf.Min(_listScroll.y, maxScroll);
            _stickToBottom = _listScroll.y >= maxScroll - size * 0.5f;

            int first = Mathf.Max(0, Mathf.FloorToInt(_listScroll.y / size));
            int last = Mathf.Min(logs.Count, first + Mathf.CeilToInt(area.height / size) + 1);
            for (int i = first; i < last; i++)
            {
                DrawRow(logs[i], i, new Rect(0f, i * size, width, size));
            }

            GUI.EndScrollView();
        }

        private void DrawRow(LogEntry entry, int index, Rect row)
        {
            bool selected = ReferenceEquals(entry, _selected);
            Texture2D background = selected ? _skin.SelectedTexture : index % 2 == 0 ? _skin.RowEvenTexture : _skin.RowOddTexture;
            if (GUI.Button(row, GUIContent.none, GUIStyle.none)) Select(entry);
            GUI.DrawTexture(row, background);

            float size = _skin.Size;
            float mark = Mathf.Max(3f, size * 0.2f);
            _skin.Fill(new Rect(row.x, row.y, mark, row.height), KindColor(entry.Kind));
            Texture2D icon = LogViewerIcons.Get(KindIcon(entry.Kind));
            if (icon)
            {
                float iconSize = size * 0.7f;
                DrawIcon(icon, new Rect(row.x + mark + size * 0.15f, row.y + (row.height - iconSize) * 0.5f, iconSize, iconSize), KindColor(entry.Kind));
                mark += size;
            }

            float right = row.xMax;
            if (_viewer.Store.Collapse) right = DrawColumn(right, row, GetNumberText(entry.Count), _countBadge);
            if (_viewer.ShowFps) right = DrawColumn(right, row, entry.Sample.FpsText, _columnText);
            if (_viewer.ShowMemory) right = DrawColumn(right, row, entry.Sample.MemoryText, _columnText);
            if (_viewer.ShowScene) right = DrawColumn(right, row, entry.Sample.SceneName, _columnText);
            if (_viewer.ShowTime) right = DrawColumn(right, row, entry.Sample.TimeText, _columnText);

            Rect text = new Rect(row.x + mark, row.y, Mathf.Max(0f, right - row.x - mark), row.height);
            GUI.Label(text, entry.Condition, row.height > size ? _wrapRowText : _rowText);
        }

        /// <summary>줄 오른쪽 끝부터 왼쪽으로 칸을 하나 그리고, 남은 오른쪽 끝을 돌려줌.</summary>
        private float DrawColumn(float right, Rect row, string text, GUIStyle style)
        {
            _content.text = text;
            float width = style.CalcSize(_content).x + _skin.Size * 0.5f;
            Rect rect = new Rect(right - width, row.y, width, row.height);
            GUI.Label(rect, text, style);
            return rect.x;
        }

        private void Select(LogEntry entry)
        {
            _selected = entry;
            _selectedSample = entry != null ? entry.SampleIndex : -1;
            _stackScroll = Vector2.zero;
        }

        /// <summary>거르기·묶기를 바꾼 뒤 고른 로그가 목록에 보이게 스크롤함.</summary>
        private void ScrollToSelected()
        {
            if (_selected == null) return;

            System.Collections.Generic.IReadOnlyList<LogEntry> logs = _viewer.Store.Visible;
            for (int i = 0; i < logs.Count; i++)
            {
                if (!ReferenceEquals(logs[i], _selected)) continue;

                _listScroll.y = i * _rowHeight;
                _stickToBottom = false;
                return;
            }
        }

        // ---------- 스택 추적 ----------

        private void DrawStack(Rect area)
        {
            if (area.height <= 0f) return;

            GUI.DrawTexture(area, _skin.RowEvenTexture);
            if (_selected == null) return;

            float barWidth = _skin.Skin.verticalScrollbar.fixedWidth;
            float width = area.width - barWidth;
            if (!ReferenceEquals(_detailEntry, _selected) || Mathf.Abs(_stackWidth - width) > 0.5f)
            {
                _detailEntry = _selected;
                _stackWidth = width;
                _conditionContent.text = _selected.Condition;
                _stackContent.text = _selected.StackTrace;
                _stackHeight = _skin.WrapLabel.CalcHeight(_conditionContent, width) + _skin.Size * 0.25f +
                               _skin.WrapLabel.CalcHeight(_stackContent, width) + _skin.Size;
            }

            DebugGui.HandleDragScroll(area, GetInstanceID() ^ 0x3, ref _stackScroll, false, true);
            _stackScroll = GUI.BeginScrollView(area, _stackScroll, new Rect(0f, 0f, width, _stackHeight), false, false);
            float conditionHeight = _skin.WrapLabel.CalcHeight(_conditionContent, width);
            GUI.Label(new Rect(0f, 0f, width, conditionHeight), _conditionContent, _skin.WrapLabel);
            float stackY = conditionHeight + _skin.Size * 0.25f;
            GUI.Label(new Rect(0f, stackY, width, _stackHeight - stackY), _stackContent, _skin.WrapLabel);
            GUI.EndScrollView();
        }

        // ---------- 그래프 ----------

        /// <summary>
        /// 로그마다 남긴 샘플을 왼쪽에서 오른쪽으로 그림. 초록 점은 FPS, 파란 점은 메모리, 아래 막대는 그 로그의 종류 색.
        /// 높이는 보관 중인 전체 로그의 최솟값·최댓값에 맞춰 가로로 넘겨도 위아래가 바뀌지 않고, 누르면 그 샘플의 로그를 고름.
        /// </summary>
        private void DrawGraph(Rect area)
        {
            if (area.height <= 0f) return;

            GUI.DrawTexture(area, _skin.RowEvenTexture);
            LogStore store = _viewer.Store;
            System.Collections.Generic.IReadOnlyList<LogSample> samples = store.Samples;
            float barHeight = _skin.Skin.horizontalScrollbar.fixedHeight;
            float contentWidth = samples.Count * GraphColumnWidth;
            Rect plot = new Rect(area.x, area.y + _skin.Size, area.width, Mathf.Max(1f, area.height - _skin.Size * 2f - barHeight));

            DebugGui.HandleDragScroll(area, GetInstanceID() ^ 0x4, ref _graphScroll, true, false);
            _graphScroll = GUI.BeginScrollView(area, _graphScroll, new Rect(0f, 0f, Mathf.Max(contentWidth, area.width), area.height - barHeight), false, false);
            GUI.EndScrollView();

            if (store.Version != _legendVersion)
            {
                _legendVersion = store.Version;
                bool anyFps = store.HasFps;
                bool anySample = samples.Count > 0;
                _graphMaxFpsText = anyFps ? "Max FPS " + store.MaxFps.ToString("0.0") : "Max FPS -";
                _graphMinFpsText = anyFps ? "Min FPS " + store.MinFps.ToString("0.0") : "Min FPS -";
                _graphMaxMemoryText = "Memory " + (anySample ? store.MaxMemoryMb : 0f).ToString("0.000") + " MB";
                _graphMinMemoryText = "Memory " + (anySample ? store.MinMemoryMb : 0f).ToString("0.000") + " MB";
                _graphAvgFpsText = anyFps ? "Avg FPS " + store.AvgFps.ToString("0.0") : "Avg FPS -";
                _graphAvgMemoryText = "Memory " + store.AvgMemoryMb.ToString("0.000") + " MB";
            }

            int scroll = Mathf.RoundToInt(_graphScroll.x);
            Rect image = new Rect(area.x, plot.y, area.width, plot.height + GraphPointSize);
            if (Event.current.type == EventType.Repaint)
            {
                UpdateGraphTexture(Mathf.RoundToInt(image.width), Mathf.RoundToInt(image.height), plot.height, scroll);
                GUI.DrawTexture(image, _graphTexture);
            }

            DrawGraphLegend(area.x, area.y, _graphMaxFpsText, _graphMaxMemoryText);
            float minLegendRight = DrawGraphLegend(area.x, plot.yMax + GraphPointSize, _graphMinFpsText, _graphMinMemoryText);
            DrawGraphLegend(minLegendRight + _skin.Size * 2f, plot.yMax + GraphPointSize, _graphAvgFpsText, _graphAvgMemoryText);

            Event e = Event.current;
            if (e.type == EventType.MouseUp && e.button == 0 && plot.Contains(e.mousePosition) && !DebugGui.WasDragged)
            {
                int index = Mathf.FloorToInt((e.mousePosition.x - area.x + scroll) / GraphColumnWidth);
                if (index >= 0 && index < samples.Count && index < store.All.Count)
                {
                    // 위 목록에서 그 로그(묶어 보기면 그 묶음)를 골라 보이게 스크롤하고, 그래프 강조는 누른 칸에 둠.
                    LogEntry entry = store.All[index];
                    LogEntry shown = store.Collapse ? store.FindGroup(entry) ?? entry : entry;
                    Select(shown);
                    _selectedSample = index;
                    ScrollToSelected();
                    e.Use();
                }
            }
        }

        /// <summary>로그·스크롤·고른 로그·크기 중 하나가 바뀌었을 때만 그래프 텍스처를 다시 그림.</summary>
        private void UpdateGraphTexture(int width, int height, float plotHeight, int scroll)
        {
            width = Mathf.Max(1, width);
            height = Mathf.Max(1, height);
            LogStore store = _viewer.Store;
            bool resized = !_graphTexture || _graphTexture.width != width || _graphTexture.height != height;
            if (!resized && scroll == _graphScrollPx && _selectedSample == _graphSelected)
            {
                // 새 로그만 들어온 경우는 매 프레임 로그가 와도 텍스처를 0.1초에 한 번까지만 다시 올림.
                if (store.Version == _graphVersion) return;
                if (Time.realtimeSinceStartup - _graphRedrawTime < GraphRedrawInterval) return;
            }

            if (resized)
            {
                if (_graphTexture) Destroy(_graphTexture);
                _graphTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                _graphPixels = new Color32[width * height];
            }

            _graphVersion = store.Version;
            _graphRedrawTime = Time.realtimeSinceStartup;
            _graphScrollPx = scroll;
            _graphSelected = _selectedSample;
            System.Array.Clear(_graphPixels, 0, _graphPixels.Length);

            System.Collections.Generic.IReadOnlyList<LogSample> samples = store.Samples;
            int column = (int)GraphColumnWidth;
            int point = (int)GraphPointSize;
            int plot = Mathf.Clamp(Mathf.RoundToInt(plotHeight), 0, height);
            int first = Mathf.Clamp(scroll / column, 0, samples.Count);
            int last = Mathf.Min(samples.Count, first + width / column + 2);
            float minFps = store.MinFps, maxFps = store.MaxFps, minMemory = store.MinMemoryMb, maxMemory = store.MaxMemoryMb;
            Color32 fpsColor = DebugGui.FpsColor;
            Color32 memoryColor = DebugGui.MemoryColor;
            Color32 selectedColor = DebugGui.Selected;
            for (int i = first; i < last; i++)
            {
                int x = i * column - scroll;
                LogSample sample = samples[i];
                if (i == _selectedSample) FillPixels(x, 0, column, plot, selectedColor, width, height);
                if (i < store.All.Count) FillPixels(x, plot, column - 1, point, KindColor(store.All[i].Kind), width, height);
                if (sample.HasFps) FillPixels(x, PointY(sample.Fps, minFps, maxFps, plot, point), column, point, fpsColor, width, height);
                FillPixels(x, PointY(sample.MemoryMb, minMemory, maxMemory, plot, point), column, point, memoryColor, width, height);
            }

            _graphTexture.SetPixels32(_graphPixels);
            _graphTexture.Apply(false);
        }

        /// <summary>값을 그래프 위쪽부터 잰 픽셀 높이로 바꿈(위가 최댓값).</summary>
        private static int PointY(float value, float min, float max, int plot, int point)
        {
            float t = max - min > 0.0001f ? (value - min) / (max - min) : 0.5f;
            return Mathf.RoundToInt((1f - t) * (plot - point));
        }

        /// <summary>위쪽 기준 좌표의 사각형을 픽셀 배열에 칠함. 텍스처는 아래쪽이 0행이라 뒤집어 넣음.</summary>
        private void FillPixels(int x, int top, int width, int height, Color32 color, int texWidth, int texHeight)
        {
            int xMin = Mathf.Max(0, x);
            int xMax = Mathf.Min(texWidth, x + width);
            int yMin = Mathf.Max(0, top);
            int yMax = Mathf.Min(texHeight, top + height);
            for (int y = yMin; y < yMax; y++)
            {
                int row = (texHeight - 1 - y) * texWidth;
                for (int px = xMin; px < xMax; px++) _graphPixels[row + px] = color;
            }
        }

        // ---------- 아래 줄 ----------

        private void DrawBottomBar(Rect area)
        {
            GUI.DrawTexture(area, _skin.BarTexture);
            LogSample sample = _selected?.Sample;
            if (sample == null) return;

            if (!ReferenceEquals(sample, _detailSample))
            {
                _detailSample = sample;
                _detailText = "Time " + sample.TimeText + "    Scene " + sample.SceneName + "    Memory " + sample.MemoryText +
                              " MB    FPS " + sample.FpsText;
            }

            GUI.Label(area, _detailText, _skin.Label);
        }

        // ---------- 정보 화면 ----------

        private void DrawInfo(Rect screen)
        {
            float size = _skin.Size;
            if (Time.unscaledTime >= _infoRefreshTime)
            {
                _infoRefreshTime = Time.unscaledTime + 0.5f;
                FillInfoValues();
            }

            float inset = size * 0.5f;
            GUILayout.BeginArea(screen);
            DebugGui.HandleDragScroll(screen, GetInstanceID() ^ 0x5, ref _infoScroll, false, true);
            _infoScroll = GUILayout.BeginScrollView(_infoScroll);
            GUILayout.Space(inset);
            GUILayout.BeginHorizontal();
            GUILayout.Space(inset);
            GUILayout.BeginVertical();

            for (int i = 0; i < InfoLabels.Length; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(InfoLabels[i], _infoKey, GUILayout.Width(_infoKeyWidth), GUILayout.MinHeight(size * 0.75f));
                GUILayout.Label(_infoValues[i], _infoValue, GUILayout.MinHeight(size * 0.75f));
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(inset);
            GUILayout.Label("Toolbar buttons", _infoHeading, GUILayout.Height(size));
            GUILayout.BeginHorizontal();
            _viewer.ShowClearOnSceneLoadButton = InfoToggle("Clear On Load", LogViewerIcon.ClearOnLoad, _viewer.ShowClearOnSceneLoadButton, size);
            _viewer.ShowTimeButton = InfoToggle("Time", LogViewerIcon.Time, _viewer.ShowTimeButton, size);
            _viewer.ShowSceneButton = InfoToggle("Scene", LogViewerIcon.Scene, _viewer.ShowSceneButton, size);
            _viewer.ShowMemoryButton = InfoToggle("Memory", LogViewerIcon.Memory, _viewer.ShowMemoryButton, size);
            _viewer.ShowFpsButton = InfoToggle("FPS", LogViewerIcon.Fps, _viewer.ShowFpsButton, size);
            _viewer.ShowSearch = InfoToggle("Search", LogViewerIcon.Search, _viewer.ShowSearch, size);
            _viewer.ShowCopyButton = InfoToggle("Copy", LogViewerIcon.Copy, _viewer.ShowCopyButton, size);
            _viewer.ShowSaveButton = InfoToggle("Save", LogViewerIcon.Save, _viewer.ShowSaveButton, size);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(inset);
            GUILayout.BeginHorizontal();
            GUILayout.Label(_sizeText, _infoHeading, GUILayout.Width(_infoKeyWidth), GUILayout.Height(size));
            EventType typeBefore = Event.current.type;
            int hotBefore = GUIUtility.hotControl;
            float next = GUILayout.HorizontalSlider(_viewer.Size, LogViewer.MinSize, LogViewer.MaxSize, GUILayout.Width(screen.width * 0.5f), GUILayout.Height(size));
            DebugGui.ReleaseDragIfCaptured(typeBefore, hotBefore);
            if (Mathf.Abs(next - _viewer.Size) >= 1f) _viewer.Size = next;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(inset);
            if (GUILayout.Button("Back", _iconButton, GUILayout.Width(size * 5f), GUILayout.Height(size * 2f))) _showInfo = false;
            DrawLastIcon(LogViewerIcon.Back, Color.white);
            GUILayout.Space(size);

            GUILayout.EndVertical();
            GUILayout.Space(inset);
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private bool InfoToggle(string text, LogViewerIcon icon, bool on, float size)
        {
            _content.text = text;
            float width = Mathf.Max(size * 3f, _iconButton.CalcSize(_content).x + size * 0.5f);
            bool next = GUILayout.Button(text, on ? _iconActiveButton : _iconButton, GUILayout.Width(width), GUILayout.Height(size * 2f)) ? !on : on;
            DrawLastIcon(icon, on ? Color.white : DebugGui.Text);
            return next;
        }

        /// <summary>바로 앞에 GUILayout으로 그린 버튼에 아이콘을 얹음.</summary>
        private void DrawLastIcon(LogViewerIcon icon, Color tint)
        {
            Texture2D texture = LogViewerIcons.Get(icon);
            if (texture && Event.current.type == EventType.Repaint) DrawIcon(texture, IconRect(GUILayoutUtility.GetLastRect()), tint);
        }

        /// <summary>정보 화면 값. InfoLabels와 같은 순서. 0.5초마다 새로 만듦.</summary>
        private void FillInfoValues()
        {
            int i = 0;
            _infoValues[i++] = Application.productName + "  " + Application.version;
            _infoValues[i++] = _viewer.BuildInfo;
            _infoValues[i++] = SystemInfo.deviceModel + "  " + SystemInfo.deviceType + "  " + SystemInfo.deviceName;
            _infoValues[i++] = SystemInfo.graphicsDeviceName + "  " + SystemInfo.graphicsMemorySize + " MB  max texture " + SystemInfo.maxTextureSize;
            _infoValues[i++] = Screen.width + " x " + Screen.height;
            _infoValues[i++] = SystemInfo.systemMemorySize + " MB";
            _infoValues[i++] = _viewer.Store.UsedMb.ToString("0.000", CultureInfo.InvariantCulture) + " MB";
            _infoValues[i++] = _viewer.GcMemoryMb.ToString("0.000", CultureInfo.InvariantCulture) + " MB";
            _infoValues[i++] = SystemInfo.operatingSystem;
            _infoValues[i++] = DateTime.Now.ToString(CultureInfo.CurrentCulture);
            _infoValues[i++] = _viewer.StartedAt;
            _infoValues[i++] = Time.realtimeSinceStartup.ToString("0", CultureInfo.InvariantCulture) + " s";
            _infoValues[i++] = _viewer.FpsText;
            _infoValues[i++] = _viewer.SceneName;
            _infoValues[i++] = _viewer.UserData;
            _infoValues[i] = Application.unityVersion;
        }

        private static Color KindColor(LogKind kind)
        {
            switch (kind)
            {
                case LogKind.Warning: return DebugGui.WarningColor;
                case LogKind.Error: return DebugGui.ErrorColor;
                default: return DebugGui.LogColor;
            }
        }

        private static string GetNumberText(int value)
        {
            if (value < 0 || value >= CachedNumberCount) return value.ToString(CultureInfo.InvariantCulture);

            return NumberCache[value] ?? (NumberCache[value] = value.ToString(CultureInfo.InvariantCulture));
        }
    }
}
