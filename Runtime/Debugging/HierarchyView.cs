using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 런타임 인스펙터 위쪽의 하이어라키. 불러온 장면과 DontDestroyOnLoad 장면의 오브젝트를 나무 모양으로 보여 줌.
    /// 누르면 고르고(Ctrl 누르고 누르면 더하기·빼기, Shift는 범위), 고른 오브젝트를 인스펙터가 보여 줌.
    /// 길게 누른 뒤 끌면 그 오브젝트를 인스펙터의 오브젝트 참조 칸에 넣을 수 있음. 검색어를 넣으면 이름에 그 글이 든 오브젝트만 평평하게 보임.
    /// 보이는 줄만 그리며, 오브젝트 이름은 1초마다 다시 읽음.
    /// </summary>
    internal sealed class HierarchyView
    {
        private const string SearchControlName = "HuliacDev.Hierarchy.Search";
        private const float LongPressSeconds = 0.4f;
        private const float NameRefreshSeconds = 1f;
        private const string Expanded = "▼";
        private const string Collapsed = "►";

        private readonly RuntimeInspectorPanel _panel;
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<Scene> _scenes = new List<Scene>();
        private readonly List<GameObject> _roots = new List<GameObject>();
        private readonly List<Transform> _selection = new List<Transform>();
        private readonly List<Transform> _searchResults = new List<Transform>();
        private readonly HashSet<int> _expanded = new HashSet<int>();
        private readonly HashSet<int> _collapsedScenes = new HashSet<int>();
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _sceneNames = new Dictionary<int, string>();
        private string _search = string.Empty;
        private string _pathText = string.Empty;
        private Transform _pathFor;
        private Transform _anchor;
        private Transform _pressed;
        private Vector2 _scroll;
        private Rect _searchRect;
        private Rect _listScreenRect;
        private Scene _dontDestroyScene;
        private float _pressTime;
        private float _namesRefreshTime;
        private bool _hasDontDestroyScene;
        private bool _scrollToSelection;

        public HierarchyView(RuntimeInspectorPanel panel)
        {
            _panel = panel;
        }

        /// <summary>검색 칸에 적는 중인지.</summary>
        public bool IsEditingText { get; private set; }

        /// <summary>마지막으로 고른 오브젝트. 없으면 null.</summary>
        public Transform Primary => _selection.Count > 0 ? _selection[_selection.Count - 1] : null;

        /// <summary>DontDestroyOnLoad 장면을 알려 줌. 그 장면에 있는 오브젝트(인스펙터 자신 등)가 넘겨 줌.</summary>
        public void SetDontDestroyScene(Scene scene)
        {
            _dontDestroyScene = scene;
            _hasDontDestroyScene = scene.IsValid();
        }

        /// <summary>오브젝트 하나만 고르고 부모를 펼쳐 보이게 함(인스펙터의 참조 따라가기).</summary>
        public void Select(Transform target)
        {
            _selection.Clear();
            if (target)
            {
                _selection.Add(target);
                _anchor = target;
                for (Transform parent = target.parent; parent; parent = parent.parent)
                {
                    _expanded.Add(parent.GetInstanceID());
                }

                _collapsedScenes.Remove(target.gameObject.scene.handle);
                _scrollToSelection = true;
            }

            _pathFor = null;
        }

        public void DeselectAll()
        {
            _selection.Clear();
            _anchor = null;
            _pathFor = null;
        }

        /// <summary>패널이 꺼질 때 누름·편집 상태를 지움.</summary>
        public void ResetInput()
        {
            _pressed = null;
            IsEditingText = false;
        }

        public void Draw(Rect area, DebugGuiSkin skin)
        {
            float size = skin.Size;
            GUI.DrawTexture(area, skin.RowEvenTexture);
            RemoveDestroyedSelection();
            HandleLongPress();

            Rect searchRow = new Rect(area.x, area.y, area.width, size);
            DrawSearch(searchRow, skin);

            Rect pathRow = new Rect(area.x, area.yMax - size, area.width, size);
            Rect list = new Rect(area.x, searchRow.yMax, area.width, Mathf.Max(0f, pathRow.y - searchRow.yMax));
            if (Event.current.type == EventType.Layout) RebuildRows();

            DrawList(list, skin);
            DrawPath(pathRow, skin);

            // 끌기 없이 뗐거나 다른 줄에서 뗐어도 눌렀던 줄을 비워, 나중에 다른 곳을 끌 때 그 줄이 끌리지 않게 함.
            // 끌어서 스크롤한 뒤의 손 떼기는 DebugGui가 이미 써 버려(Used) type으로는 볼 수 없으므로 rawType으로 봄.
            if (Event.current.rawType == EventType.MouseUp) _pressed = null;
        }

        // ---------- 검색 ----------

        private void DrawSearch(Rect row, DebugGuiSkin skin)
        {
            float size = skin.Size;
            float buttonWidth = _selection.Count > 0 ? size * 4f : 0f;
            Rect field = new Rect(row.x, row.y, row.width - buttonWidth, row.height);
            _searchRect = field;

            EventType typeBefore = Event.current.type;
            int hotBefore = GUIUtility.hotControl;
            GUI.SetNextControlName(SearchControlName);
            string next = GUI.TextField(field, _search);
            DebugGui.ReleaseDragIfCaptured(typeBefore, hotBefore);
            if (_search.Length == 0 && GUI.GetNameOfFocusedControl() != SearchControlName) GUI.Label(field, "Search", skin.DimLabel);
            IsEditingText = GUI.GetNameOfFocusedControl() == SearchControlName;

            if (!string.Equals(next, _search, StringComparison.Ordinal))
            {
                _search = next;
                _scroll = Vector2.zero;
                _namesRefreshTime = 0f;
            }

            if (buttonWidth > 0f && GUI.Button(new Rect(field.xMax, row.y, buttonWidth, row.height), "Deselect"))
            {
                DeselectAll();
            }
        }

        /// <summary>검색 칸 밖을 누르면 검색 칸에서 빠져나옴. 패널이 그리기 전에 부름.</summary>
        public void ReleaseSearchFocusOnClick()
        {
            Event e = Event.current;
            if (IsEditingText && e.type == EventType.MouseDown && !_searchRect.Contains(e.mousePosition))
            {
                GUI.FocusControl(null);
                IsEditingText = false;
            }
        }

        // ---------- 목록 ----------

        private void RebuildRows()
        {
            float now = Time.unscaledTime;
            bool refreshNames = now >= _namesRefreshTime;
            if (refreshNames)
            {
                _names.Clear();
                _sceneNames.Clear();
                _namesRefreshTime = now + NameRefreshSeconds;
            }

            _rows.Clear();
            CollectScenes();
            if (_search.Length > 0)
            {
                if (refreshNames) CollectSearchResults();
                for (int i = 0; i < _searchResults.Count; i++)
                {
                    if (_searchResults[i]) _rows.Add(new Row(_searchResults[i], default, 0, false));
                }

                return;
            }

            for (int i = 0; i < _scenes.Count; i++)
            {
                Scene scene = _scenes[i];
                _rows.Add(new Row(null, scene, 0, true));
                if (_collapsedScenes.Contains(scene.handle)) continue;

                scene.GetRootGameObjects(_roots);
                for (int r = 0; r < _roots.Count; r++)
                {
                    AddTransform(_roots[r].transform, 1);
                }
            }
        }

        private void AddTransform(Transform transform, int depth)
        {
            _rows.Add(new Row(transform, default, depth, false));
            if (!_expanded.Contains(transform.GetInstanceID())) return;

            for (int i = 0; i < transform.childCount; i++)
            {
                AddTransform(transform.GetChild(i), depth + 1);
            }
        }

        private void CollectScenes()
        {
            _scenes.Clear();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) _scenes.Add(scene);
            }

            if (_hasDontDestroyScene && _dontDestroyScene.IsValid()) _scenes.Add(_dontDestroyScene);
        }

        private void CollectSearchResults()
        {
            _searchResults.Clear();
            for (int i = 0; i < _scenes.Count; i++)
            {
                _scenes[i].GetRootGameObjects(_roots);
                for (int r = 0; r < _roots.Count; r++)
                {
                    CollectMatches(_roots[r].transform);
                }
            }
        }

        private void CollectMatches(Transform transform)
        {
            if (GetName(transform).IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0) _searchResults.Add(transform);
            for (int i = 0; i < transform.childCount; i++)
            {
                CollectMatches(transform.GetChild(i));
            }
        }

        private void DrawList(Rect area, DebugGuiSkin skin)
        {
            float size = skin.Size;
            float contentHeight = _rows.Count * size;
            float barWidth = contentHeight > area.height ? skin.Skin.verticalScrollbar.fixedWidth : 0f;
            float width = area.width - barWidth;

            if (_scrollToSelection && Event.current.type == EventType.Layout)
            {
                _scrollToSelection = false;
                int index = FindRow(Primary);
                if (index >= 0 && (index * size < _scroll.y || (index + 1) * size > _scroll.y + area.height))
                {
                    _scroll.y = Mathf.Max(0f, index * size - area.height * 0.5f);
                }
            }

            _listScreenRect = new Rect(GUIUtility.GUIToScreenPoint(area.position), area.size);
            DebugGui.HandleDragScroll(area, _panel.GetInstanceID() ^ 0x11, ref _scroll, false, true);
            _scroll = GUI.BeginScrollView(area, _scroll, new Rect(0f, 0f, width, contentHeight), false, false);
            int first = Mathf.Max(0, Mathf.FloorToInt(_scroll.y / size));
            int last = Mathf.Min(_rows.Count, first + Mathf.CeilToInt(area.height / size) + 1);
            for (int i = first; i < last; i++)
            {
                DrawRow(_rows[i], i, new Rect(0f, i * size, width, size), skin);
            }

            GUI.EndScrollView();
        }

        private void DrawRow(Row row, int index, Rect rect, DebugGuiSkin skin)
        {
            float size = skin.Size;
            float indent = row.Depth * size * 0.6f;
            Rect arrow = new Rect(rect.x + indent, rect.y, size, size);
            Rect label = new Rect(arrow.xMax, rect.y, Mathf.Max(0f, rect.xMax - arrow.xMax), size);

            if (row.IsScene)
            {
                bool open = !_collapsedScenes.Contains(row.Scene.handle);
                GUI.DrawTexture(rect, skin.BarTexture);
                if (GUI.Button(arrow, open ? Expanded : Collapsed, skin.Label) || GUI.Button(label, GetSceneName(row.Scene), skin.BoldLabel))
                {
                    if (open) _collapsedScenes.Add(row.Scene.handle);
                    else _collapsedScenes.Remove(row.Scene.handle);
                }

                return;
            }

            Transform transform = row.Transform;
            if (!transform) return;

            bool selected = _selection.Contains(transform);
            if (selected) GUI.DrawTexture(rect, skin.SelectedTexture);
            else if (index % 2 == 1) GUI.DrawTexture(rect, skin.RowOddTexture);

            if (transform.childCount > 0 && _search.Length == 0)
            {
                int id = transform.GetInstanceID();
                bool open = _expanded.Contains(id);
                if (GUI.Button(arrow, open ? Expanded : Collapsed, skin.Label))
                {
                    if (open) _expanded.Remove(id);
                    else _expanded.Add(id);
                }
            }

            GUIStyle style = transform.gameObject.activeInHierarchy ? skin.Label : skin.DimLabel;
            GUI.Label(label, GetName(transform), style);
            HandleRowPress(transform, label);
        }

        /// <summary>
        /// 줄을 누르고 뗀 것을 고르기로 봄. 끌어서 스크롤한 뒤 뗀 것은 DebugGui가 이벤트를 써 버려 여기까지 오지 않음.
        /// </summary>
        private void HandleRowPress(Transform transform, Rect rect)
        {
            Event e = Event.current;
            if (e.button != 0 || !rect.Contains(e.mousePosition)) return;
            // 목록 맨 아래에서 일부만 보이는 줄의 가려진 부분(경로 줄 자리)은 누름으로 보지 않음.
            if (!_listScreenRect.Contains(GUIUtility.GUIToScreenPoint(e.mousePosition))) return;

            if (e.type == EventType.MouseDown)
            {
                _pressed = transform;
                _pressTime = Time.unscaledTime;
            }
            else if (e.type == EventType.MouseUp && _pressed == transform && !_panel.IsDraggingObject)
            {
                _pressed = null;
                Click(transform, e.control || e.command, e.shift);
                e.Use();
            }
        }

        /// <summary>
        /// 누른 채로 길게 있다가 끌기 시작하면 오브젝트 끌기로 바꿈. 끌어서 스크롤하기가 이벤트를 쓰기 전에 확인함.
        /// 이미 끌어서 스크롤하는 중이면 길게 누르기를 취소함.
        /// </summary>
        private void HandleLongPress()
        {
            Event e = Event.current;
            if (e.type != EventType.MouseDrag || !_pressed || _panel.IsDraggingObject) return;
            if (DebugGui.WasDragged)
            {
                _pressed = null;
                return;
            }

            if (Time.unscaledTime - _pressTime < LongPressSeconds) return;

            DebugGui.CancelDragScroll();
            _panel.BeginDragObject(_pressed.gameObject);
            _pressed = null;
            e.Use();
        }

        private void Click(Transform transform, bool toggle, bool range)
        {
            if (range && _anchor)
            {
                int from = FindRow(_anchor);
                int to = FindRow(transform);
                if (from >= 0 && to >= 0)
                {
                    if (!toggle) _selection.Clear();
                    int step = from <= to ? 1 : -1;
                    for (int i = from; ; i += step)
                    {
                        Transform rowTransform = _rows[i].Transform;
                        if (rowTransform && !_selection.Contains(rowTransform)) _selection.Add(rowTransform);
                        if (i == to) break;
                    }

                    // 마지막으로 누른 것이 인스펙터에 보이게 맨 뒤로 옮김.
                    _selection.Remove(transform);
                    _selection.Add(transform);
                    _pathFor = null;
                    return;
                }
            }

            if (toggle)
            {
                if (!_selection.Remove(transform)) _selection.Add(transform);
            }
            else
            {
                _selection.Clear();
                _selection.Add(transform);
            }

            _anchor = transform;
            _pathFor = null;
        }

        private int FindRow(Transform transform)
        {
            if (!transform) return -1;

            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Transform == transform) return i;
            }

            return -1;
        }

        private void RemoveDestroyedSelection()
        {
            for (int i = _selection.Count - 1; i >= 0; i--)
            {
                if (!_selection[i]) _selection.RemoveAt(i);
            }
        }

        // ---------- 경로 ----------

        private void DrawPath(Rect row, DebugGuiSkin skin)
        {
            GUI.DrawTexture(row, skin.BarTexture);
            Transform primary = Primary;
            if (!primary) return;

            if (primary != _pathFor)
            {
                _pathFor = primary;
                _pathText = BuildPath(primary);
            }

            GUI.Label(row, _pathText, skin.DimLabel);
        }

        private string BuildPath(Transform transform)
        {
            string path = transform.name;
            for (Transform parent = transform.parent; parent; parent = parent.parent)
            {
                path = parent.name + "/" + path;
            }

            return GetSceneName(transform.gameObject.scene) + "/" + path;
        }

        // ---------- 이름 캐시 ----------

        private string GetName(Transform transform)
        {
            int id = transform.GetInstanceID();
            if (_names.TryGetValue(id, out string name)) return name;

            name = transform.name;
            _names[id] = name;
            return name;
        }

        private string GetSceneName(Scene scene)
        {
            if (_sceneNames.TryGetValue(scene.handle, out string name)) return name;

            name = scene.name;
            if (string.IsNullOrEmpty(name)) name = "(Untitled)";
            _sceneNames[scene.handle] = name;
            return name;
        }

        private readonly struct Row
        {
            public readonly Transform Transform;
            public readonly Scene Scene;
            public readonly int Depth;
            public readonly bool IsScene;

            public Row(Transform transform, Scene scene, int depth, bool isScene)
            {
                Transform = transform;
                Scene = scene;
                Depth = depth;
                IsScene = isScene;
            }
        }
    }
}
