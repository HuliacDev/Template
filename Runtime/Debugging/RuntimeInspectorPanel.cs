using UnityEngine;
using UnityEngine.SceneManagement;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 런타임 인스펙터(기본 I 키, GameManagerBase가 이 오브젝트를 켜고 끔). 이 RectTransform 자리에 위는 하이어라키, 아래는 인스펙터를
    /// IMGUI로 그림. 캔버스의 scaleFactor로 크기를 맞추므로 캔버스 기준 해상도에서 보던 크기 그대로 보임.
    /// 그 자리의 uGUI가 함께 눌리지 않도록 같은 오브젝트에 <see cref="RaycastBlocker"/> 를 둠(없으면 더함).
    /// 오브젝트가 꺼져 있으면 OnGUI가 불리지 않아 비용이 없음.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class RuntimeInspectorPanel : MonoBehaviour
    {
        /// <summary>캔버스 기준 해상도에서의 한 줄 높이. 글자 크기는 그 절반.</summary>
        private const float BaseSize = 28f;

        /// <summary>DebugGui.SetEditing에 쓰는 이 화면의 비트.</summary>
        private const int EditingBit = 2;

        [Tooltip("하이어라키가 차지하는 높이 비율(나머지는 인스펙터).")]
        [Range(0.2f, 0.8f)]
        [SerializeField] private float hierarchyRatio = 0.5f;

        private readonly Vector3[] _corners = new Vector3[4];
        private readonly GUIContent _tooltipContent = new GUIContent();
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
        private bool _hasPendingTarget;

        internal InspectorPopup Popup => _popup;

        /// <summary>하이어라키에서 끌고 있는 오브젝트가 있는지.</summary>
        internal bool IsDraggingObject => _dragged;

        internal GameObject DraggedObject => _dragged;

        private void Awake()
        {
            _rect = (RectTransform)transform;
            _canvas = GetComponentInParent<Canvas>();
            if (!TryGetComponent(out RaycastBlocker _)) gameObject.AddComponent<RaycastBlocker>();

            _popup = new InspectorPopup();
            _hierarchy = new HierarchyView(this);
            _inspector = new InspectorView(this);
            _hierarchy.SetDontDestroyScene(FindDontDestroyScene());
        }

        private void OnDisable()
        {
            _popup?.Close();
            _hierarchy?.ResetInput();
            _inspector?.ResetInput();
            _dragged = null;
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

            if (_skin == null) _skin = new DebugGuiSkin(BaseSize);

            Matrix4x4 previousMatrix = GUI.matrix;
            GUISkin previousSkin = GUI.skin;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUI.skin = _skin.Skin;
            GUI.depth = -999;

            Rect area = new Rect(screenRect.x / scale, screenRect.y / scale, screenRect.width / scale, screenRect.height / scale);
            Event e = Event.current;
            if (e.type == EventType.Layout) UpdateTarget();

            _hierarchy.ReleaseSearchFocusOnClick();
            _inspector.ReleaseFocusOnClick();
            float hierarchyHeight = Mathf.Round(area.height * hierarchyRatio);
            _hierarchy.Draw(new Rect(area.x, area.y, area.width, hierarchyHeight), _skin);
            _inspector.Draw(new Rect(area.x, area.y + hierarchyHeight, area.width, area.height - hierarchyHeight), _skin);

            DrawDragged(e);
            DrawTooltip(e);
            _popup.Draw(area, _skin);

            DebugGui.SetEditing(EditingBit, _hierarchy.IsEditingText || _inspector.IsEditingText || _popup.IsEditingText);
            GUI.skin = previousSkin;
            GUI.matrix = previousMatrix;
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
                _pendingTarget = null;
                return;
            }

            if (primary == _lastPrimary && (primary || !(_inspector.Target is GameObject))) return;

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
