using System;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer;
using ZLogger;
using Object = UnityEngine.Object;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 런타임 인스펙터(기본 I 키, GameManagerBase가 이 오브젝트를 켜고 끔). 이 RectTransform 자리에 위는 하이어라키, 아래는 인스펙터를
    /// Unity 에디터처럼 보이게 IMGUI로 그림. 캔버스의 scaleFactor로 크기를 맞추므로 캔버스 기준 해상도에서 보던 크기 그대로 보임.
    /// 왼쪽·아래 가장자리를 끌면 창의 폭·높이가, Inspector 탭을 끌면 하이어라키와 인스펙터의 나눔이 바뀌고 PlayerPrefs에 남음.
    /// 가장자리나 탭을 두 번 누르면 처음 크기로 돌아감. Hierarchy 탭 줄 오른쪽 슬라이더로 글자·줄 크기를 바꿈(큰 화면 대비).
    /// 고른 오브젝트, 바꾼 값, 켜고 끈 것, 더하고 뺀 컴포넌트, 누른 버튼 메서드를 로그에 남겨, 입력 로그(InputLogger)의 키·클릭이 무엇을 바꿨는지 알 수 있게 함.
    /// 그 자리의 uGUI가 함께 눌리지 않도록 같은 오브젝트에 <see cref="RaycastBlocker"/> 를 둠(없으면 더함).
    /// 오브젝트가 꺼져 있으면 OnGUI가 불리지 않아 비용이 없음.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class RuntimeInspectorPanel : MonoBehaviour
    {
        /// <summary>캔버스 기준 해상도에서의 한 줄 높이 기본값. 글자 크기는 그 절반쯤. 화면에서 MinSize~MaxSize로 바꿀 수 있음.</summary>
        private const float DefaultSize = 28f;
        private const float MinSize = 16f;
        private const float MaxSize = 64f;

        /// <summary>값을 바꾸는 동안(글자 입력, 끌어서 바꾸기) 로그를 한 줄로 모으는 시간. 이만큼 바뀌지 않으면 마지막 값을 남김.</summary>
        private const float ChangeLogDelay = 0.6f;

        /// <summary>DebugGui.SetEditing에 쓰는 이 화면의 비트.</summary>
        private const int EditingBit = 2;

        private const string PrefsPrefix = "HuliacDev.RuntimeInspector.";
        private const float MinRatio = 0.15f;
        private const float MaxRatio = 0.85f;

        private enum ResizeMode
        {
            None,
            Width,
            Height,
            Both,
            Split
        }

        [Tooltip("하이어라키가 차지하는 높이 비율(나머지는 인스펙터).")]
        [Range(MinRatio, MaxRatio)]
        [SerializeField] private float hierarchyRatio = 0.5f;

        private readonly Vector3[] _corners = new Vector3[4];
        private readonly GUIContent _tooltipContent = new GUIContent();
        private readonly GUIContent _tabContent = new GUIContent();
        private readonly System.Text.StringBuilder _pathBuilder = new System.Text.StringBuilder(128);
        private ILogger<RuntimeInspectorPanel> _logger;
        private InspectorPopup _popup;
        private HierarchyView _hierarchy;
        private InspectorView _inspector;
        private DebugGuiSkin _skin;
        private RectTransform _rect;
        private Canvas _canvas;
        private GameObject _dragged;
        private Transform _lastPrimary;
        private object _pendingTarget;
        private string _draggedName = string.Empty;
        private Vector2 _defaultOffsetMin;
        private Vector2 _resizeStartMouse;
        private Vector2 _resizeStartOffsetMin;
        private Vector2 _resizeStartSize;
        private Vector2 _resizeStartCorner;
        private float _defaultRatio;
        private float _resizeStartRatio;
        private float _splitHeight;
        private float _splitMin;
        private float _splitMax;
        private float _size = DefaultSize;
        private float _nextSize = DefaultSize;
        private float _changeLogTime;
        private string _changeKey;
        private string _changeMessage;
        private ResizeMode _resizeMode;
        private bool _hasPendingTarget;

        internal InspectorPopup Popup => _popup;

        /// <summary>하이어라키에서 끌고 있는 오브젝트가 있는지.</summary>
        internal bool IsDraggingObject => _dragged;

        internal GameObject DraggedObject => _dragged;

        /// <summary>VContainer가 로거를 넣음. 주입되지 않은 장면에서도 동작하며, 그때는 로그를 남기지 않음.</summary>
        [Inject]
        public void Construct(ILogger<RuntimeInspectorPanel> logger)
        {
            _logger = logger;
        }

        /// <summary>인스펙터에서 한 일을 바로 로그에 남김(켜고 끄기, 컴포넌트 더하기·빼기, 버튼 메서드).</summary>
        internal void Report(string message)
        {
            FlushChange();
            if (_logger != null) _logger.ZLogInformation($"[RuntimeInspector] {message}");
        }

        /// <summary>
        /// 값 바꾸기를 로그에 남김. 같은 칸(key)을 이어서 바꾸는 동안(글자 입력, 끌기)은 모았다가, 다른 칸을 바꾸거나
        /// ChangeLogDelay만큼 멈추거나 창을 닫으면 마지막 값 한 줄만 남김.
        /// </summary>
        internal void ReportChange(string key, string message)
        {
            if (_changeKey != null && !string.Equals(_changeKey, key, StringComparison.Ordinal)) FlushChange();
            _changeKey = key;
            _changeMessage = message;
            _changeLogTime = Time.unscaledTime;
        }

        private void FlushChange()
        {
            if (_changeKey == null) return;

            if (_logger != null) _logger.ZLogInformation($"[RuntimeInspector] {_changeMessage}");
            _changeKey = null;
            _changeMessage = null;
        }

        private void Update()
        {
            if (_changeKey != null && Time.unscaledTime - _changeLogTime >= ChangeLogDelay) FlushChange();
        }

        /// <summary>장면 경로("장면/부모/자식")를 만듦. 로그용이라 고를 때만 부름.</summary>
        internal string GetPath(Transform target)
        {
            _pathBuilder.Clear();
            AppendPath(target);
            _pathBuilder.Insert(0, '/').Insert(0, target.gameObject.scene.name);
            return _pathBuilder.ToString();
        }

        private void AppendPath(Transform target)
        {
            if (target.parent)
            {
                AppendPath(target.parent);
                _pathBuilder.Append('/');
            }

            _pathBuilder.Append(target.name);
        }

        private void Awake()
        {
            _rect = (RectTransform)transform;
            _canvas = GetComponentInParent<Canvas>();
            if (!TryGetComponent(out RaycastBlocker _)) gameObject.AddComponent<RaycastBlocker>();

            _popup = new InspectorPopup();
            _hierarchy = new HierarchyView(this);
            _inspector = new InspectorView(this);
            _hierarchy.SetDontDestroyScene(FindDontDestroyScene());
            _defaultOffsetMin = _rect.offsetMin;
            _defaultRatio = hierarchyRatio;
            LoadLayout();
            _size = Mathf.Clamp(PlayerPrefs.GetFloat(PrefsPrefix + "size", DefaultSize), MinSize, MaxSize);
            _nextSize = _size;
        }

        private void OnDisable()
        {
            FlushChange();
            // 글자 크기는 끄는 동안 바뀔 때마다 저장하지 않고 닫을 때 한 번 남김.
            if (!Mathf.Approximately(PlayerPrefs.GetFloat(PrefsPrefix + "size", DefaultSize), _nextSize))
            {
                PlayerPrefs.SetFloat(PrefsPrefix + "size", _nextSize);
                PlayerPrefs.Save();
            }

            _popup?.Close();
            _hierarchy?.ResetInput();
            _inspector?.ResetInput();
            _dragged = null;
            if (_resizeMode != ResizeMode.None)
            {
                // 끄는 중에 꺼지면 잡고 있던 마우스를 풀어, 다른 IMGUI 화면이 눌리지 않는 일이 없게 함.
                GUIUtility.hotControl = 0;
                SaveLayout();
            }

            _resizeMode = ResizeMode.None;
            DebugGui.SetEditing(EditingBit, false);
        }

        private void OnDestroy()
        {
            _popup?.Dispose();
            _skin?.Dispose();
            _skin = null;
        }

        /// <summary>
        /// 인스펙터의 → 버튼. GameObject·컴포넌트는 하이어라키에서 그 오브젝트를 고르고, 그 밖의 오브젝트(에셋)는 인스펙터에 바로 보여 줌.
        /// </summary>
        internal void InspectReference(Object target)
        {
            Transform transformTarget = target is GameObject go ? go.transform : target is Component component ? component.transform : null;
            if (transformTarget)
            {
                _hierarchy.Select(transformTarget);
                return;
            }

            _hierarchy.DeselectAll();
            _pendingTarget = target;
            _hasPendingTarget = true;
        }

        internal void BeginDragObject(GameObject target)
        {
            _dragged = target;
            _draggedName = target ? target.name : string.Empty;
        }

        internal void EndDragObject()
        {
            _dragged = null;
        }

        private void OnGUI()
        {
            if (!TryGetScreenRect(out Rect screenRect, out float scale)) return;

            // 글자 크기는 칸 수가 바뀌지 않게 Layout 이벤트에서만 바꿈.
            if (_skin != null && Event.current.type == EventType.Layout && !Mathf.Approximately(_nextSize, _size))
            {
                _size = _nextSize;
                _skin.Dispose();
                _skin = null;
            }

            if (_skin == null) _skin = new DebugGuiSkin(_size, true);

            Matrix4x4 previousMatrix = GUI.matrix;
            GUISkin previousSkin = GUI.skin;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUI.skin = _skin.Skin;
            GUI.depth = -999;

            Rect area = new Rect(screenRect.x / scale, screenRect.y / scale, screenRect.width / scale, screenRect.height / scale);
            Event e = Event.current;
            if (e.type == EventType.Layout)
            {
                UpdateTarget();
                KeepOnScreen(area, scale);
            }

            // 왼쪽·아래 가장자리는 크기 손잡이 자리. 내용은 그 안쪽에 그림. 손잡이를 먼저 처리해 그 누름이 내용으로 가지 않게 함.
            float grip = Mathf.Max(6f, Mathf.Round(_skin.Size * 0.3f));
            float tabHeight = Mathf.Round(_skin.Size * 0.9f);
            Rect content = new Rect(area.x + grip, area.y, area.width - grip, area.height - grip);
            _splitMin = Mathf.Min(tabHeight * 2f, content.height * 0.5f);
            _splitMax = Mathf.Max(_splitMin, content.height - tabHeight * 2f);
            float hierarchyHeight = Mathf.Round(Mathf.Clamp(content.height * hierarchyRatio, _splitMin, _splitMax));
            Rect hierarchyTab = new Rect(content.x, content.y, content.width, tabHeight);
            Rect inspectorTab = new Rect(content.x, content.y + hierarchyHeight, content.width, tabHeight);
            _splitHeight = content.height;
            HandleResize(new Rect(area.x, area.yMax - grip, grip, grip), ResizeMode.Both, area, scale, e);
            HandleResize(new Rect(area.x, area.y, grip, area.height - grip), ResizeMode.Width, area, scale, e);
            HandleResize(new Rect(content.x, content.yMax, content.width, grip), ResizeMode.Height, area, scale, e);
            HandleResize(inspectorTab, ResizeMode.Split, area, scale, e);

            _hierarchy.ReleaseSearchFocusOnClick();
            _inspector.ReleaseFocusOnClick();
            DrawTab(hierarchyTab, "Hierarchy");
            DrawSizeSlider(hierarchyTab);
            _hierarchy.Draw(new Rect(content.x, hierarchyTab.yMax, content.width, hierarchyHeight - tabHeight), _skin);
            DrawTab(inspectorTab, "Inspector");
            _inspector.Draw(new Rect(content.x, inspectorTab.yMax, content.width, content.yMax - inspectorTab.yMax), _skin);
            DrawGrips(area, content, grip);

            DrawDragged(e);
            DrawTooltip(e);
            _popup.Draw(area, _skin);

            DebugGui.SetEditing(EditingBit, _hierarchy.IsEditingText || _inspector.IsEditingText || _popup.IsEditingText);
            GUI.skin = previousSkin;
            GUI.matrix = previousMatrix;
        }

        /// <summary>에디터 창처럼 어두운 띠 위에 밝은 탭 하나를 그림.</summary>
        private void DrawTab(Rect bar, string title)
        {
            if (Event.current.type != EventType.Repaint) return;

            GUI.DrawTexture(bar, _skin.Tab.normal.background);
            _tabContent.text = title;
            float width = _skin.Tab.CalcSize(_tabContent).x + _skin.Size * 0.8f;
            Rect tab = new Rect(bar.x, bar.y + 1f, Mathf.Min(width, bar.width), bar.height - 1f);
            GUI.DrawTexture(tab, _skin.BackgroundTexture);
            _skin.Fill(new Rect(tab.x, tab.y, tab.width, Mathf.Max(1f, Mathf.Round(_skin.Size * 0.07f))), DebugGui.EditorActive);
            GUI.Label(new Rect(tab.x + _skin.Size * 0.3f, tab.y, tab.width - _skin.Size * 0.3f, tab.height), _tabContent, _skin.Label);
        }

        /// <summary>탭 줄 오른쪽의 글자·줄 크기 슬라이더. 바꾼 값은 다음 Layout 이벤트에 스킨을 다시 만들어 적용함.</summary>
        private void DrawSizeSlider(Rect bar)
        {
            // 폭을 글자 크기가 아닌 탭 줄 폭에 맞춰, 끄는 동안 슬라이더가 늘거나 줄지 않게 함.
            float width = Mathf.Min(160f, bar.width * 0.3f);
            Rect slider = new Rect(bar.xMax - width - _skin.Size * 0.3f, bar.y, width, bar.height);
            Rect label = new Rect(slider.x - _skin.Size * 1.1f, bar.y, _skin.Size * 1.1f, bar.height);
            GUI.Label(label, "Aa", _skin.DimLabel);
            float next = GUI.HorizontalSlider(new Rect(slider.x, slider.y + (slider.height - _skin.Size * 0.4f) * 0.5f, slider.width, _skin.Size * 0.4f),
                _nextSize, MinSize, MaxSize);
            next = Mathf.Round(next);
            if (!Mathf.Approximately(next, _nextSize)) _nextSize = next;
        }

        /// <summary>왼쪽·아래 가장자리 손잡이 띠와 왼쪽 아래 모서리 표시를 그림.</summary>
        private void DrawGrips(Rect area, Rect content, float grip)
        {
            if (Event.current.type != EventType.Repaint) return;

            Color line = _resizeMode == ResizeMode.None ? DebugGui.EditorLine : DebugGui.EditorActive;
            _skin.Fill(new Rect(area.x, area.y, grip, area.height), DebugGui.EditorTab);
            _skin.Fill(new Rect(content.x, content.yMax, content.width, grip), DebugGui.EditorTab);
            _skin.Fill(new Rect(content.x - 1f, area.y, 1f, content.height), line);
            _skin.Fill(new Rect(content.x, content.yMax, content.width, 1f), line);

            // 가운데 짧은 줄무늬로 잡는 자리임을 보임.
            float mark = _skin.Size * 1.2f;
            Color dots = DebugGui.EditorDimText;
            _skin.Fill(new Rect(area.x + grip * 0.5f - 1f, area.y + (content.height - mark) * 0.5f, 2f, mark), dots);
            _skin.Fill(new Rect(content.x + (content.width - mark) * 0.5f, content.yMax + grip * 0.5f - 1f, mark, 2f), dots);
            _skin.Fill(new Rect(area.x + 1f, area.yMax - 3f, grip - 2f, 2f), dots);
            _skin.Fill(new Rect(area.x + 1f, area.yMax - grip + 1f, 2f, grip - 2f), dots);
        }

        /// <summary>
        /// 크기 손잡이 하나를 처리함. 누르면 마우스를 잡고, 끄는 동안 RectTransform의 왼쪽·아래 가장자리(offsetMin)나 나눔 비율을 바꾸고,
        /// 떼면 PlayerPrefs에 남김. 두 번 누르면 처음 크기로 되돌림. 손잡이마다 매 이벤트 같은 순서로 불러 컨트롤 ID가 맞게 함.
        /// </summary>
        private void HandleResize(Rect handle, ResizeMode mode, Rect area, float scale, Event e)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button != 0 || !handle.Contains(e.mousePosition) || _popup.IsOpen) return;

                    if (e.clickCount == 2)
                    {
                        ResetLayout(mode);
                        e.Use();
                        return;
                    }

                    GUIUtility.hotControl = id;
                    _resizeMode = mode;
                    _resizeStartMouse = e.mousePosition;
                    _resizeStartOffsetMin = _rect.offsetMin;
                    _resizeStartSize = area.size;
                    _resizeStartCorner = new Vector2(area.xMax, area.y);
                    _resizeStartRatio = hierarchyRatio;
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) return;

                    ApplyResize(e.mousePosition - _resizeStartMouse, scale);
                    e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id) return;

                    GUIUtility.hotControl = 0;
                    SaveLayout();
                    _resizeMode = ResizeMode.None;
                    e.Use();
                    break;
            }
        }

        /// <summary>
        /// 끈 거리(IMGUI 좌표 = 캔버스 단위)만큼 폭·높이·나눔을 바꿈. 폭·높이는 한 줄 높이 8개보다 작게, 화면보다 크게 하지 않음.
        /// 오른쪽·위 가장자리는 그대로 두고 왼쪽·아래 가장자리만 움직임.
        /// </summary>
        private void ApplyResize(Vector2 delta, float scale)
        {
            float min = _skin.Size * 8f;
            Vector2 offsetMin = _rect.offsetMin;
            if (_resizeMode == ResizeMode.Width || _resizeMode == ResizeMode.Both)
            {
                // 오른쪽 가장자리에서 화면 왼쪽 끝까지만 늘림.
                float width = Mathf.Clamp(_resizeStartSize.x - delta.x, min, Mathf.Max(min, _resizeStartCorner.x));
                offsetMin.x = _resizeStartOffsetMin.x + (_resizeStartSize.x - width);
            }

            if (_resizeMode == ResizeMode.Height || _resizeMode == ResizeMode.Both)
            {
                // 위 가장자리에서 화면 아래 끝까지만 늘림.
                float height = Mathf.Clamp(_resizeStartSize.y + delta.y, min, Mathf.Max(min, Screen.height / scale - _resizeStartCorner.y));
                offsetMin.y = _resizeStartOffsetMin.y - (height - _resizeStartSize.y);
            }

            if (_resizeMode == ResizeMode.Split && _splitHeight > 0f)
            {
                // 그릴 때와 같은 범위로 막아, 탭이 멈춘 뒤에도 비율만 움직여 반대로 끌 때 반응이 늦는 일이 없게 함.
                float start = Mathf.Clamp(_resizeStartRatio * _splitHeight, _splitMin, _splitMax);
                float split = Mathf.Clamp(start + delta.y, _splitMin, _splitMax);
                hierarchyRatio = Mathf.Clamp(split / _splitHeight, MinRatio, MaxRatio);
                return;
            }

            _rect.offsetMin = offsetMin;
        }

        /// <summary>
        /// 저장된 크기가 지금 화면(해상도·캔버스 배율이 바뀐 경우)보다 커서 왼쪽·아래 가장자리가 화면 밖이면 안으로 들임.
        /// 손잡이가 화면 밖이면 잡을 수도, 두 번 눌러 되돌릴 수도 없기 때문.
        /// </summary>
        private void KeepOnScreen(Rect area, float scale)
        {
            Vector2 offsetMin = _rect.offsetMin;
            float overLeft = -area.x;
            float overBottom = area.yMax - Screen.height / scale;
            // 저장값이 너무 작아 거의 안 보이면(손잡이를 잡을 수 없으면) 처음 크기로 되돌림.
            if (area.width < 40f || area.height < 40f)
            {
                _rect.offsetMin = _defaultOffsetMin;
                return;
            }

            if (overLeft <= 0.5f && overBottom <= 0.5f) return;

            if (overLeft > 0.5f) offsetMin.x += overLeft;
            if (overBottom > 0.5f) offsetMin.y += overBottom;
            _rect.offsetMin = offsetMin;
        }

        /// <summary>두 번 누른 손잡이에 해당하는 크기(나눔 탭이면 나눔, 가장자리면 폭·높이)를 프리팹 값으로 되돌림.</summary>
        private void ResetLayout(ResizeMode mode)
        {
            // 저장한 값을 지워, 나중에 프리팹 기본 크기를 바꾸면 그 값을 따르게 함.
            if (mode == ResizeMode.Split)
            {
                hierarchyRatio = _defaultRatio;
                PlayerPrefs.DeleteKey(PrefsPrefix + "hierarchyRatio");
            }
            else
            {
                _rect.offsetMin = _defaultOffsetMin;
                PlayerPrefs.DeleteKey(PrefsPrefix + "offsetMinX");
                PlayerPrefs.DeleteKey(PrefsPrefix + "offsetMinY");
            }

            PlayerPrefs.Save();
        }

        /// <summary>저장한 창 크기와 나눔을 불러옴. 화면 밖으로 나간 값은 KeepOnScreen이 첫 Layout 때 안으로 들임.</summary>
        private void LoadLayout()
        {
            if (PlayerPrefs.HasKey(PrefsPrefix + "offsetMinX") && PlayerPrefs.HasKey(PrefsPrefix + "offsetMinY"))
            {
                _rect.offsetMin = new Vector2(PlayerPrefs.GetFloat(PrefsPrefix + "offsetMinX"), PlayerPrefs.GetFloat(PrefsPrefix + "offsetMinY"));
            }

            hierarchyRatio = Mathf.Clamp(PlayerPrefs.GetFloat(PrefsPrefix + "hierarchyRatio", hierarchyRatio), MinRatio, MaxRatio);
        }

        /// <summary>끈 손잡이에 해당하는 값만 남김(나눔 탭이면 나눔, 가장자리면 폭·높이).</summary>
        private void SaveLayout()
        {
            if (_resizeMode == ResizeMode.Split)
            {
                PlayerPrefs.SetFloat(PrefsPrefix + "hierarchyRatio", hierarchyRatio);
            }
            else
            {
                Vector2 offsetMin = _rect.offsetMin;
                PlayerPrefs.SetFloat(PrefsPrefix + "offsetMinX", offsetMin.x);
                PlayerPrefs.SetFloat(PrefsPrefix + "offsetMinY", offsetMin.y);
            }

            PlayerPrefs.Save();
        }

        /// <summary>하이어라키에서 고른 것이 바뀌었거나 에셋을 따라갔으면 인스펙터 대상을 바꿈. Layout 이벤트에서만 바꿔 칸 수를 맞춤.</summary>
        private void UpdateTarget()
        {
            Transform primary = _hierarchy.Primary;
            if (_hasPendingTarget)
            {
                _hasPendingTarget = false;
                _lastPrimary = primary;
                _inspector.Target = _pendingTarget;
                if (_pendingTarget is Object asset && asset) Report("Inspecting asset " + asset.name + " (" + asset.GetType().Name + ")");
                _pendingTarget = null;
                return;
            }

            if (primary == _lastPrimary && (primary || !(_inspector.Target is GameObject))) return;

            if (primary && primary != _lastPrimary) Report("Selected " + GetPath(primary));
            _lastPrimary = primary;
            _inspector.Target = primary ? primary.gameObject : null;
        }

        /// <summary>끌고 있는 오브젝트 이름을 마우스 옆에 그리고, 칸이 아닌 곳에 놓으면 끌기를 끝냄.</summary>
        private void DrawDragged(Event e)
        {
            if (!_dragged) return;

            if (e.type == EventType.MouseUp)
            {
                _dragged = null;
                return;
            }

            if (e.type != EventType.Repaint) return;

            Rect label = new Rect(e.mousePosition.x + _skin.Size * 0.5f, e.mousePosition.y, _skin.Size * 8f, _skin.Size);
            GUI.DrawTexture(label, _skin.SelectedTexture);
            GUI.Label(label, _draggedName, _skin.Label);
        }

        /// <summary>[Tooltip]이 있는 이름 칸 위에 마우스를 두면 설명을 그림.</summary>
        private void DrawTooltip(Event e)
        {
            if (e.type != EventType.Repaint || string.IsNullOrEmpty(GUI.tooltip) || _popup.IsOpen) return;

            _tooltipContent.text = GUI.tooltip;
            float width = Mathf.Min(_skin.Size * 12f, _skin.WrapLabel.CalcSize(_tooltipContent).x);
            float height = _skin.WrapLabel.CalcHeight(_tooltipContent, width);
            Rect box = new Rect(e.mousePosition.x + _skin.Size * 0.5f, e.mousePosition.y + _skin.Size * 0.5f, width, height);
            GUI.DrawTexture(box, _skin.BarTexture);
            GUI.Label(box, _tooltipContent, _skin.WrapLabel);
        }

        /// <summary>이 RectTransform의 화면 영역(IMGUI 좌표, 위가 0)과 캔버스 배율을 구함.</summary>
        private bool TryGetScreenRect(out Rect rect, out float scale)
        {
            rect = default;
            scale = 1f;
            if (!_rect) return false;

            Camera camera = null;
            if (_canvas)
            {
                Canvas root = _canvas.rootCanvas;
                scale = Mathf.Max(0.01f, root.scaleFactor);
                if (root.renderMode != RenderMode.ScreenSpaceOverlay) camera = root.worldCamera;
            }

            _rect.GetWorldCorners(_corners);
            Vector2 bottomLeft = RectTransformUtility.WorldToScreenPoint(camera, _corners[0]);
            Vector2 topRight = RectTransformUtility.WorldToScreenPoint(camera, _corners[2]);
            rect = new Rect(bottomLeft.x, Screen.height - topRight.y, topRight.x - bottomLeft.x, topRight.y - bottomLeft.y);
            return rect.width > 1f && rect.height > 1f;
        }

        /// <summary>잠깐 만든 오브젝트를 DontDestroyOnLoad로 옮겨 그 장면을 알아냄(그 장면은 앱이 끝날 때까지 같음).</summary>
        private static Scene FindDontDestroyScene()
        {
            GameObject probe = new GameObject("HuliacDev.DontDestroyOnLoadProbe");
            DontDestroyOnLoad(probe);
            Scene scene = probe.scene;
            DestroyImmediate(probe);
            return scene;
        }
    }
}
