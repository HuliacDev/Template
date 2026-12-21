using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 런타임 인스펙터 아래쪽의 인스펙터. 고른 GameObject의 켜기·이름·태그·레이어와 컴포넌트(켜기, 빼기, 더하기)를,
    /// 그 밖의 오브젝트(머티리얼, ScriptableObject 등)는 그 멤버를 보여 주고 고치게 함.
    /// 값 칸: bool, 숫자(이름을 끌어 바꾸기, [Range]는 슬라이더), 문자열, enum(플래그 포함), Vector·Quaternion·Rect·Bounds,
    /// Color(색 고르기), 오브젝트 참조(고르기, 하이어라키에서 끌어 넣기, 따라가기, 텍스처 미리보기), 배열·List(크기 바꾸기),
    /// [Serializable] 클래스·구조체(5단계까지 펼치기)와 [InspectorButton] 메서드 버튼.
    /// IMGUI 레이아웃은 이벤트마다 같은 칸을 그려야 하므로, 칸 수가 바뀌는 변경(펼치기, 크기, 고른 값)은 다음 Layout 이벤트에 적용함.
    /// 열어 둔 동안 값 글자를 매 프레임 만드는 할당이 있으며, 닫아 두면 그리지 않음.
    /// </summary>
    internal sealed class InspectorView
    {
        private const int NestLimit = 5;
        private const int FieldNameCount = 1024;
        private const int MaxCollectionSize = 100000;
        private const string FieldNamePrefix = "HuliacDev.Inspector.Field";
        private const float LabelRefreshSeconds = 1f;
        private const float DragPixelsPerStep = 4f;

        private static readonly string[] FieldNames = CreateFieldNames();
        private static readonly List<string> ElementLabels = new List<string>();
        private static string[] _layerLabels;
        private static object[] _layerValues;
        private static string[] _componentTypeLabels;
        private static object[] _componentTypes;

        private readonly RuntimeInspectorPanel _panel;
        private readonly HashSet<long> _toggled = new HashSet<long>();
        private readonly List<Component> _components = new List<Component>();
        private readonly Dictionary<Type, string> _typeNames = new Dictionary<Type, string>();
        private readonly Dictionary<Type, EnumInfo> _enums = new Dictionary<Type, EnumInfo>();
        private readonly Dictionary<int, string> _objectLabels = new Dictionary<int, string>();
        private readonly GUIContent _content = new GUIContent();
        private readonly Action<int> _onListPick;
        private readonly Func<int, bool> _isFlagChecked;
        private readonly Action<int> _onFlagToggle;
        private readonly Action<Color> _onColorChanged;
        private object _target;
        private DebugGuiSkin _skin;
        private object[] _listValues;
        private Type _flagsType;
        private EnumInfo _flagsInfo;
        private GameObject _addComponentTarget;
        private Component _componentToRemove;
        private GameObject _activeTarget;
        private InspectorMethod _methodToInvoke;
        private object _methodOwner;
        private string _sizeText;
        private object _pendingValue;
        private string _focusedName = string.Empty;
        private string _editName;
        private string _editBuffer = string.Empty;
        private Vector2 _scroll;
        private long _pendingKey;
        private long _pendingToggleKey;
        private long _listKey;
        private long _flagsKey;
        private long _colorKey;
        private long _dragKey;
        private long _sizeKey;
        private ulong _flagsValue;
        private double _dragStartValue;
        private float _dragStartX;
        private float _labelWidth;
        private float _size;
        private float _labelRefreshTime;
        private int _fieldIndex;
        private ListAction _listAction;
        private bool _hasPending;
        private bool _hasPendingToggle;
        private bool _activeValue;
        private bool _lastInputFocused;
        private bool _colorIs32;
        private bool _pendingConsumed;

        private enum ListAction
        {
            SetValue,
            AddComponent
        }

        public InspectorView(RuntimeInspectorPanel panel)
        {
            _panel = panel;
            _onListPick = OnListPick;
            _isFlagChecked = IsFlagChecked;
            _onFlagToggle = OnFlagToggle;
            _onColorChanged = OnColorChanged;
        }

        /// <summary>보고 있는 오브젝트. 바꾸면 고르던 값·스크롤을 지움.</summary>
        public object Target
        {
            get => _target;
            set
            {
                if (ReferenceEquals(_target, value)) return;

                _target = value;
                _scroll = Vector2.zero;
                _hasPending = false;
                _hasPendingToggle = false;
                _componentToRemove = null;
                _activeTarget = null;
                _methodToInvoke = null;
                _methodOwner = null;
                _sizeKey = 0;
                _sizeText = null;
                _editName = null;
                _panel.Popup.Close();
            }
        }

        /// <summary>값 칸에 적는 중인지.</summary>
        public bool IsEditingText { get; private set; }

        /// <summary>적는 중에 다른 곳을 누르면 입력 칸에서 빠져나옴. 누른 곳이 입력 칸이면 그 칸이 바로 포커스를 가져감. 패널이 그리기 전에 부름.</summary>
        public void ReleaseFocusOnClick()
        {
            if (!IsEditingText || Event.current.type != EventType.MouseDown) return;

            // 적던 글(_editName)은 다음 Layout에서 포커스가 바뀐 것을 보고 버림. 이 이벤트에서 비우면 배열 크기 칸이 적던 값을 잃음.
            GUI.FocusControl(null);
        }

        public void ResetInput()
        {
            _dragKey = 0;
            _editName = null;
            IsEditingText = false;
        }

        public void Draw(Rect area, DebugGuiSkin skin)
        {
            _skin = skin;
            _size = skin.Size;
            _fieldIndex = 0;
            Event e = Event.current;
            bool layout = e.type == EventType.Layout;
            if (layout) ApplyDeferredChanges();

            GUI.DrawTexture(area, skin.BackgroundTexture);
            if (_target is Object unityObject && !unityObject) _target = null;

            if (Time.unscaledTime >= _labelRefreshTime)
            {
                _labelRefreshTime = Time.unscaledTime + LabelRefreshSeconds;
                _objectLabels.Clear();
            }

            if (layout)
            {
                _focusedName = GUI.GetNameOfFocusedControl();
                // 포커스가 Enter·Esc가 아닌 길(대상 바꾸기, 팝업, 다른 칸 누르기)로 옮겨 갔으면 적던 글을 버려,
                // 다음에 같은 이름의 칸을 누를 때 예전 글이 섞이지 않게 함.
                if (_editName != null && !string.Equals(_focusedName, _editName, StringComparison.Ordinal)) _editName = null;
            }
            HandleEditKeys(e);

            GUILayout.BeginArea(area);
            if (_target == null)
            {
                GUILayout.Label("Select an object in the hierarchy.", skin.DimLabel, GUILayout.Height(_size));
                GUILayout.EndArea();
                IsEditingText = false;
                return;
            }

            DebugGui.HandleDragScroll(new Rect(0f, 0f, area.width, area.height), _panel.GetInstanceID() ^ 0x21, ref _scroll, false, true);
            _scroll = GUILayout.BeginScrollView(_scroll);
            // 에디터처럼 이름 칸은 폭의 45%, 한 줄 높이 4개보다 좁지 않게 함.
            _labelWidth = Mathf.Max(_size * 4f, area.width * 0.45f);

            if (_target is GameObject go) DrawGameObject(go);
            else DrawObject(_target);

            GUILayout.Space(_size);
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            IsEditingText = _focusedName != null && _focusedName.StartsWith(FieldNamePrefix, StringComparison.Ordinal);
            if (layout && !_pendingConsumed) _hasPending = false;
        }

        // ---------- 미뤄 둔 변경 ----------

        private void ApplyDeferredChanges()
        {
            _pendingConsumed = !_hasPending;
            if (_hasPendingToggle)
            {
                _hasPendingToggle = false;
                if (!_toggled.Remove(_pendingToggleKey)) _toggled.Add(_pendingToggleKey);
            }

            if (_componentToRemove)
            {
                _panel.Report("Removed component " + GetTypeName(_componentToRemove.GetType()) + " from " + _panel.GetPath(_componentToRemove.transform));
                Object.Destroy(_componentToRemove);
                _componentToRemove = null;
            }

            // 켜면 Awake·OnEnable이 컴포넌트를 더할 수 있어 칸 수가 바뀌므로 Layout 때 적용함.
            if (_activeTarget)
            {
                _activeTarget.SetActive(_activeValue);
                _panel.Report((_activeValue ? "Activated " : "Deactivated ") + _panel.GetPath(_activeTarget.transform));
            }

            _activeTarget = null;

            // 버튼 메서드가 칸 수를 바꿀 수 있으므로(List에 더하기 등) Layout 때 부름.
            if (_methodToInvoke != null)
            {
                InspectorMethod method = _methodToInvoke;
                object owner = _methodOwner;
                _methodToInvoke = null;
                _methodOwner = null;
                if (!(owner is Object unityOwner) || unityOwner)
                {
                    _panel.Report("Invoked " + OwnerName(owner) + "." + method.Label);
                    Exception exception = method.Invoke(owner);
                    if (exception != null) Debug.LogException(exception);
                }
            }
        }

        /// <summary>key 칸에 다음 Layout 이벤트에 넣을 값을 맡겨 둠.</summary>
        private void SetPending(long key, object value)
        {
            _pendingKey = key;
            _pendingValue = value;
            _hasPending = true;
        }

        /// <summary>맡겨 둔 값이 이 칸 것이면 꺼냄. Layout 이벤트에서만 꺼내 이벤트 사이 칸 수가 같게 함.</summary>
        private bool TakePending(long key, ref object value)
        {
            if (!_hasPending || _pendingKey != key || Event.current.type != EventType.Layout) return false;

            value = _pendingValue;
            _hasPending = false;
            _pendingConsumed = true;
            return true;
        }

        private void QueueToggle(long key)
        {
            _pendingToggleKey = key;
            _hasPendingToggle = true;
        }

        private bool IsExpanded(long key, bool defaultOpen) => defaultOpen != _toggled.Contains(key);

        // ---------- GameObject ----------

        /// <summary>
        /// 에디터 인스펙터 머리처럼 그림: 첫 줄은 켜기 체크박스와 이름, 둘째 줄은 Tag와 Layer. 그 아래 컴포넌트를 차례로 그리고 Add Component 버튼을 둠.
        /// </summary>
        private void DrawGameObject(GameObject go)
        {
            long key = go.GetInstanceID();
            GUILayout.BeginVertical(_skin.Header ?? _skin.Row);
            GUILayout.Space(_size * 0.15f);
            GUILayout.BeginHorizontal(GUILayout.Height(_size));
            GUILayout.Space(Inset);
            bool active = Checkbox(go.activeSelf);
            if (active != go.activeSelf)
            {
                _activeTarget = go;
                _activeValue = active;
            }

            string name = TextInput(go.name);
            GUILayout.Space(Inset);
            GUILayout.EndHorizontal();
            if (!string.Equals(name, go.name, StringComparison.Ordinal))
            {
                _panel.ReportChange("name" + key, "Renamed " + go.name + " to " + name);
                go.name = name;
            }

            GUILayout.BeginHorizontal(GUILayout.Height(_size));
            GUILayout.Space(Inset);
            GUILayout.Label("Tag", _skin.Label, GUILayout.Width(_size * 1.6f), GUILayout.Height(_size));
            string tag = TextInput(go.tag, GUILayout.MinWidth(_size * 2f), GUILayout.Height(_size));
            GUILayout.Label("Layer", _skin.Label, GUILayout.Width(_size * 2f), GUILayout.Height(_size));
            if (PopupButton(GetLayerLabel(go.layer), GUILayout.MinWidth(_size * 2f))) OpenLayerPicker(go, key);
            GUILayout.Space(Inset);
            GUILayout.EndHorizontal();
            GUILayout.Space(_size * 0.15f);
            GUILayout.EndVertical();
            if (!string.Equals(tag, go.tag, StringComparison.Ordinal))
            {
                string before = go.tag;
                TrySetTag(go, tag);
                // 정의되지 않은 태그는 설정되지 않으므로, 실제로 바뀐 때만 남김.
                if (!string.Equals(before, go.tag, StringComparison.Ordinal)) _panel.ReportChange("tag" + key, "Set " + go.name + ".tag = " + go.tag);
            }
            object layerValue = go.layer;
            if (TakePending(Key(key, 0x4C61), ref layerValue))
            {
                go.layer = (int)layerValue;
                _panel.Report("Set " + go.name + ".layer = " + GetLayerLabel(go.layer));
            }

            go.GetComponents(_components);
            for (int i = 0; i < _components.Count; i++)
            {
                DrawComponent(_components[i], key);
            }

            Separator();
            GUILayout.Space(_size * 0.5f);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Add Component", GUILayout.Width(Mathf.Min(_size * 9f, _labelWidth * 1.6f)), GUILayout.Height(_size))) OpenAddComponent(go);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private static void TrySetTag(GameObject go, string tag)
        {
            // 정의되지 않은 태그를 넣으면 Unity가 예외를 던짐. 적는 중에는 흔하므로 조용히 무시함.
            try
            {
                go.tag = tag;
            }
            catch (UnityException)
            {
            }
        }

        private void DrawComponent(Component component, long parentKey)
        {
            if (!component)
            {
                GUILayout.BeginHorizontal(_skin.Row, GUILayout.Height(_size));
                GUILayout.Label("Missing Script", _skin.DimLabel, GUILayout.Height(_size));
                GUILayout.EndHorizontal();
                return;
            }

            long key = Key(parentKey, component.GetInstanceID());
            bool open = IsExpanded(key, true);
            // 에디터처럼 컴포넌트 사이에 선을 긋고, 머리 줄(접기·켜기·이름)을 조금 밝은 바탕에 그림.
            Separator();
            GUILayout.BeginHorizontal(_skin.Header ?? _skin.Row, GUILayout.Height(_size));
            if (Foldout(open)) QueueToggle(key);

            if (TryGetEnabled(component, out bool enabled))
            {
                bool next = Checkbox(enabled);
                if (next != enabled)
                {
                    SetEnabled(component, next);
                    _panel.Report((next ? "Enabled " : "Disabled ") + OwnerName(component));
                }
            }

            if (GUILayout.Button(GetTypeName(component.GetType()), _skin.BoldLabel, GUILayout.Height(_size))) QueueToggle(key);
            GUILayout.FlexibleSpace();
            if (!(component is Transform) && GUILayout.Button("Remove", GUILayout.Width(_size * 2.6f), GUILayout.Height(_size * 0.8f)))
            {
                _componentToRemove = component;
            }

            GUILayout.Space(Inset);
            GUILayout.EndHorizontal();
            if (!open) return;

            GUILayout.Space(_size * 0.1f);
            DrawMembers(component, component.GetType(), key, 1);
            GUILayout.Space(_size * 0.2f);
        }

        private static bool TryGetEnabled(Component component, out bool enabled)
        {
            switch (component)
            {
                case Behaviour behaviour:
                    enabled = behaviour.enabled;
                    return true;
                case Renderer renderer:
                    enabled = renderer.enabled;
                    return true;
                case Collider collider:
                    enabled = collider.enabled;
                    return true;
                default:
                    enabled = false;
                    return false;
            }
        }

        private static void SetEnabled(Component component, bool enabled)
        {
            switch (component)
            {
                case Behaviour behaviour:
                    behaviour.enabled = enabled;
                    break;
                case Renderer renderer:
                    renderer.enabled = enabled;
                    break;
                case Collider collider:
                    collider.enabled = enabled;
                    break;
            }
        }

        // ---------- 오브젝트와 멤버 ----------

        private void DrawObject(object target)
        {
            GUILayout.BeginHorizontal(_skin.Row, GUILayout.Height(_size));
            GUILayout.Label(GetObjectLabel(target as Object, target.GetType()), _skin.BoldLabel, GUILayout.Height(_size));
            GUILayout.EndHorizontal();
            DrawMembers(target, target.GetType(), ObjectKey(target), 0);
        }

        private static long ObjectKey(object target)
        {
            return target is Object unityObject ? unityObject.GetInstanceID() : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(target);
        }

        /// <summary>멤버와 버튼 메서드를 그림. 값이 바뀐 것이 있으면 true(구조체면 부모가 다시 넣어야 함).</summary>
        private bool DrawMembers(object owner, Type type, long key, int depth)
        {
            bool changed = false;
            InspectorMember[] members = InspectorMembers.GetMembers(type);
            for (int i = 0; i < members.Length; i++)
            {
                InspectorMember member = members[i];
                if (!member.TryGetValue(owner, out object value))
                {
                    BeginRow(depth, member.DisplayName, member.Tooltip);
                    GUILayout.Label("(error)", _skin.DimLabel, GUILayout.Height(_size));
                    EndRow();
                    continue;
                }

                long memberKey = Key(key, member.Name.GetHashCode());
                if (!DrawValue(member.DisplayName, member.Tooltip, member.ValueType, ref value, memberKey, depth, member)) continue;

                if (!member.TrySetValue(owner, value)) continue;

                changed = true;
                // 중첩된 클래스·구조체 안쪽은 남기지 않음. 바깥 멤버(컴포넌트의 필드)가 바뀐 값 전체로 한 줄 남겨, 키가 번갈아 두 줄씩 남지 않게 함.
                if (!(owner is Object)) continue;

                string ownerName = OwnerName(owner);
                _panel.ReportChange(ownerName + "." + member.Name, "Set " + ownerName + "." + member.Name + " = " + DescribeValue(value));
            }

            InspectorMethod[] methods = InspectorMembers.GetMethods(type);
            for (int i = 0; i < methods.Length; i++)
            {
                GUILayout.BeginHorizontal(GUILayout.Height(_size));
                GUILayout.Space(Indent(depth));
                if (GUILayout.Button(methods[i].Label, GUILayout.Height(_size)))
                {
                    _methodToInvoke = methods[i];
                    _methodOwner = owner;
                }

                GUILayout.EndHorizontal();
            }

            return changed;
        }

        /// <summary>형식에 맞는 칸을 그림. 값이 바뀌면 value를 바꾸고 true.</summary>
        private bool DrawValue(string label, string tooltip, Type type, ref object value, long key, int depth, InspectorMember member)
        {
            bool changed = TakePending(key, ref value);
            if (changed && value is PendingResize resize) value = Resize(resize.List, type, resize.Element, resize.Count);

            if (typeof(Object).IsAssignableFrom(type)) return DrawReference(label, tooltip, type, ref value, key, depth) | changed;
            if (type == typeof(bool)) return DrawBool(label, tooltip, ref value, depth) | changed;
            if (IsNumber(type)) return DrawNumber(label, tooltip, type, ref value, key, depth, member) | changed;
            if (type == typeof(string)) return DrawString(label, tooltip, ref value, depth) | changed;
            if (type == typeof(char)) return DrawChar(label, tooltip, ref value, depth) | changed;
            if (type.IsEnum) return DrawEnum(label, tooltip, type, value, key, depth) | changed;
            if (type == typeof(Color) || type == typeof(Color32)) return DrawColor(label, tooltip, type, value, key, depth) | changed;
            if (DrawStruct(label, tooltip, type, ref value, key, depth)) return true;
            if (IsHandledStruct(type)) return changed;

            Type element = InspectorMembers.GetElementType(type);
            if (element != null) return DrawCollection(label, tooltip, type, element, ref value, key, depth) | changed;

            return DrawNested(label, tooltip, type, ref value, key, depth) | changed;
        }

        // ---------- 기본 값 ----------

        private bool DrawBool(string label, string tooltip, ref object value, int depth)
        {
            BeginRow(depth, label, tooltip);
            bool current = value is bool b && b;
            bool next = Checkbox(current);
            GUILayout.FlexibleSpace();
            EndRow();
            if (next == current) return false;

            value = next;
            return true;
        }

        private bool DrawString(string label, string tooltip, ref object value, int depth)
        {
            BeginRow(depth, label, tooltip);
            string current = value as string ?? string.Empty;
            string next = TextInput(current);
            EndRow();
            if (string.Equals(next, current, StringComparison.Ordinal)) return false;

            value = next;
            return true;
        }

        private bool DrawChar(string label, string tooltip, ref object value, int depth)
        {
            BeginRow(depth, label, tooltip);
            char current = value is char c ? c : '\0';
            string next = TextInput(current == '\0' ? string.Empty : current.ToString());
            EndRow();
            char nextChar = next.Length > 0 ? next[next.Length - 1] : '\0';
            if (nextChar == current) return false;

            value = nextChar;
            return true;
        }

        private bool DrawNumber(string label, string tooltip, Type type, ref object value, long key, int depth, InspectorMember member)
        {
            Rect labelRect = BeginRow(depth, label, tooltip);
            bool integer = IsInteger(type);
            double current = ToDouble(value);
            bool changed = false;
            double next = current;

            if (member != null && member.HasRange)
            {
                EventType typeBefore = Event.current.type;
                int hotBefore = GUIUtility.hotControl;
                float slider = GUILayout.HorizontalSlider((float)current, member.RangeMin, member.RangeMax, GUILayout.Height(_size));
                DebugGui.ReleaseDragIfCaptured(typeBefore, hotBefore);
                if (Math.Abs(slider - (float)current) > 0f)
                {
                    next = integer ? Math.Round(slider) : slider;
                    changed = true;
                }
            }
            else if (HandleLabelDrag(labelRect, key, current, integer, out double dragged))
            {
                next = dragged;
                changed = true;
            }

            string shown = FormatNumber(value);
            string text = member != null && member.HasRange
                ? TextInput(shown, GUILayout.Width(_size * 3f), GUILayout.Height(_size))
                : TextInput(shown);
            EndRow();
            if (!changed && !string.Equals(text, shown, StringComparison.Ordinal) && TryParseNumber(text, type, out object parsed))
            {
                value = parsed;
                return true;
            }

            if (!changed) return false;

            value = FromDouble(next, type);
            return true;
        }

        /// <summary>이름 칸을 누른 채 좌우로 끌면 숫자를 바꿈(4픽셀마다 한 단계, 값이 클수록 단계가 큼).</summary>
        private bool HandleLabelDrag(Rect labelRect, long key, double current, bool integer, out double result)
        {
            Event e = Event.current;
            result = current;
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (e.button != 0 || !labelRect.Contains(e.mousePosition)) return false;

                    _dragKey = key;
                    _dragStartValue = current;
                    _dragStartX = e.mousePosition.x;
                    DebugGui.CancelDragScroll();
                    e.Use();
                    return false;
                case EventType.MouseDrag:
                    if (_dragKey != key) return false;

                    double step = integer ? 1d : Math.Max(0.01d, Math.Abs(_dragStartValue) * 0.01d);
                    double steps = Math.Round((e.mousePosition.x - _dragStartX) / DragPixelsPerStep);
                    result = _dragStartValue + steps * step;
                    if (integer) result = Math.Round(result);
                    e.Use();
                    return Math.Abs(result - current) > 0d;
                case EventType.MouseUp:
                    if (_dragKey != key) return false;

                    _dragKey = 0;
                    e.Use();
                    return false;
                default:
                    return false;
            }
        }

        // ---------- enum ----------

        private bool DrawEnum(string label, string tooltip, Type type, object value, long key, int depth)
        {
            EnumInfo info = GetEnumInfo(type);
            BeginRow(depth, label, tooltip);
            int index = Array.IndexOf(info.Values, value);
            string text = index >= 0 && !info.Flags ? info.Names[index] : value != null ? value.ToString() : string.Empty;
            if (PopupButton(text))
            {
                if (info.Flags)
                {
                    _flagsKey = key;
                    _flagsType = type;
                    _flagsInfo = info;
                    _flagsValue = ToBits(value);
                    _panel.Popup.OpenFlags(label, info.Names, _isFlagChecked, _onFlagToggle);
                }
                else
                {
                    OpenValueList(label, info.Names, info.Values, index, key);
                }
            }

            EndRow();
            return false;
        }

        private bool IsFlagChecked(int index)
        {
            ulong bit = _flagsInfo.Bits[index];
            return bit == 0 ? _flagsValue == 0 : (_flagsValue & bit) == bit;
        }

        private void OnFlagToggle(int index)
        {
            ulong bit = _flagsInfo.Bits[index];
            _flagsValue = bit == 0 ? 0 : _flagsValue ^ bit;
            SetPending(_flagsKey, Enum.ToObject(_flagsType, _flagsValue));
        }

        private EnumInfo GetEnumInfo(Type type)
        {
            if (_enums.TryGetValue(type, out EnumInfo info)) return info;

            Array values = Enum.GetValues(type);
            info = new EnumInfo
            {
                Names = Enum.GetNames(type),
                Values = new object[values.Length],
                Bits = new ulong[values.Length],
                Flags = Attribute.IsDefined(type, typeof(FlagsAttribute), false)
            };
            for (int i = 0; i < values.Length; i++)
            {
                info.Values[i] = values.GetValue(i);
                info.Bits[i] = ToBits(info.Values[i]);
            }

            _enums[type] = info;
            return info;
        }

        // ---------- 색 ----------

        private bool DrawColor(string label, string tooltip, Type type, object value, long key, int depth)
        {
            bool is32 = type == typeof(Color32);
            Color color = is32 ? (Color)(value is Color32 c32 ? c32 : default) : value is Color c ? c : default;
            BeginRow(depth, label, tooltip);
            Rect swatch = GUILayoutUtility.GetRect(_size, _size, GUILayout.ExpandWidth(true), GUILayout.Height(_size));
            if (GUI.Button(swatch, GUIContent.none, GUIStyle.none))
            {
                _colorKey = key;
                _colorIs32 = is32;
                _panel.Popup.OpenColor(label, color, _onColorChanged);
            }

            _skin.Fill(swatch, new Color(color.r, color.g, color.b, 1f));
            float alphaHeight = Mathf.Max(2f, swatch.height * 0.15f);
            _skin.Fill(new Rect(swatch.x, swatch.yMax - alphaHeight, swatch.width, alphaHeight), Color.black);
            _skin.Fill(new Rect(swatch.x, swatch.yMax - alphaHeight, swatch.width * color.a, alphaHeight), Color.white);
            EndRow();
            return false;
        }

        private void OnColorChanged(Color color)
        {
            SetPending(_colorKey, _colorIs32 ? (object)(Color32)color : color);
        }

        // ---------- Unity 구조체 ----------

        private static bool IsHandledStruct(Type type)
        {
            return type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4) || type == typeof(Quaternion) ||
                   type == typeof(Vector2Int) || type == typeof(Vector3Int) || type == typeof(Rect) || type == typeof(RectInt) ||
                   type == typeof(Bounds) || type == typeof(BoundsInt);
        }

        /// <summary>Vector·Quaternion·Rect·Bounds를 축마다 숫자 칸으로 그림. 바뀌면 true. 이 형식들이 아니면 false.</summary>
        private bool DrawStruct(string label, string tooltip, Type type, ref object value, long key, int depth)
        {
            if (type == typeof(Vector2))
            {
                Vector2 v = value is Vector2 x ? x : default;
                BeginRow(depth, label, tooltip);
                bool changed = Axis("X", ref v.x, key, 1) | Axis("Y", ref v.y, key, 2);
                EndRow();
                return Assign(ref value, v, changed);
            }

            if (type == typeof(Vector3))
            {
                Vector3 v = value is Vector3 x ? x : default;
                BeginRow(depth, label, tooltip);
                bool changed = Axis("X", ref v.x, key, 1) | Axis("Y", ref v.y, key, 2) | Axis("Z", ref v.z, key, 3);
                EndRow();
                return Assign(ref value, v, changed);
            }

            if (type == typeof(Vector4) || type == typeof(Quaternion))
            {
                Vector4 v = type == typeof(Quaternion)
                    ? (value is Quaternion q ? new Vector4(q.x, q.y, q.z, q.w) : default)
                    : value is Vector4 x ? x : default;
                BeginRow(depth, label, tooltip);
                bool changed = Axis("X", ref v.x, key, 1) | Axis("Y", ref v.y, key, 2) | Axis("Z", ref v.z, key, 3) | Axis("W", ref v.w, key, 4);
                EndRow();
                if (type == typeof(Quaternion)) return Assign(ref value, new Quaternion(v.x, v.y, v.z, v.w), changed);
                return Assign(ref value, v, changed);
            }

            if (type == typeof(Vector2Int))
            {
                Vector2Int v = value is Vector2Int x ? x : default;
                int vx = v.x, vy = v.y;
                BeginRow(depth, label, tooltip);
                bool changed = AxisInt("X", ref vx, key, 1) | AxisInt("Y", ref vy, key, 2);
                EndRow();
                return Assign(ref value, new Vector2Int(vx, vy), changed);
            }

            if (type == typeof(Vector3Int))
            {
                Vector3Int v = value is Vector3Int x ? x : default;
                int vx = v.x, vy = v.y, vz = v.z;
                BeginRow(depth, label, tooltip);
                bool changed = AxisInt("X", ref vx, key, 1) | AxisInt("Y", ref vy, key, 2) | AxisInt("Z", ref vz, key, 3);
                EndRow();
                return Assign(ref value, new Vector3Int(vx, vy, vz), changed);
            }

            if (type == typeof(Rect))
            {
                Rect r = value is Rect x ? x : default;
                float rx = r.x, ry = r.y, rw = r.width, rh = r.height;
                BeginRow(depth, label, tooltip);
                bool changed = Axis("X", ref rx, key, 1) | Axis("Y", ref ry, key, 2);
                EndRow();
                BeginRow(depth, string.Empty, null);
                changed |= Axis("W", ref rw, key, 3) | Axis("H", ref rh, key, 4);
                EndRow();
                return Assign(ref value, new Rect(rx, ry, rw, rh), changed);
            }

            if (type == typeof(RectInt))
            {
                RectInt r = value is RectInt x ? x : default;
                int rx = r.x, ry = r.y, rw = r.width, rh = r.height;
                BeginRow(depth, label, tooltip);
                bool changed = AxisInt("X", ref rx, key, 1) | AxisInt("Y", ref ry, key, 2);
                EndRow();
                BeginRow(depth, string.Empty, null);
                changed |= AxisInt("W", ref rw, key, 3) | AxisInt("H", ref rh, key, 4);
                EndRow();
                return Assign(ref value, new RectInt(rx, ry, rw, rh), changed);
            }

            if (type == typeof(Bounds))
            {
                Bounds b = value is Bounds x ? x : default;
                Vector3 center = b.center, extents = b.extents;
                BeginRow(depth, label, tooltip);
                EndRow();
                BeginRow(depth + 1, "Center", null);
                bool changed = Axis("X", ref center.x, key, 1) | Axis("Y", ref center.y, key, 2) | Axis("Z", ref center.z, key, 3);
                EndRow();
                BeginRow(depth + 1, "Extents", null);
                changed |= Axis("X", ref extents.x, key, 4) | Axis("Y", ref extents.y, key, 5) | Axis("Z", ref extents.z, key, 6);
                EndRow();
                b.center = center;
                b.extents = extents;
                return Assign(ref value, b, changed);
            }

            if (type == typeof(BoundsInt))
            {
                BoundsInt b = value is BoundsInt x ? x : default;
                Vector3Int position = b.position, boundsSize = b.size;
                int px = position.x, py = position.y, pz = position.z, sx = boundsSize.x, sy = boundsSize.y, sz = boundsSize.z;
                BeginRow(depth, label, tooltip);
                EndRow();
                BeginRow(depth + 1, "Position", null);
                bool changed = AxisInt("X", ref px, key, 1) | AxisInt("Y", ref py, key, 2) | AxisInt("Z", ref pz, key, 3);
                EndRow();
                BeginRow(depth + 1, "Size", null);
                changed |= AxisInt("X", ref sx, key, 4) | AxisInt("Y", ref sy, key, 5) | AxisInt("Z", ref sz, key, 6);
                EndRow();
                return Assign(ref value, new BoundsInt(new Vector3Int(px, py, pz), new Vector3Int(sx, sy, sz)), changed);
            }

            return false;
        }

        private static bool Assign<T>(ref object value, T next, bool changed)
        {
            if (changed) value = next;
            return changed;
        }

        /// <summary>축 이름(끌어서 바꾸기)과 숫자 칸 하나.</summary>
        private bool Axis(string axis, ref float component, long key, int index)
        {
            GUILayout.Label(axis, _skin.DimLabel, GUILayout.Width(_size * 0.8f), GUILayout.Height(_size));
            Rect axisRect = GUILayoutUtility.GetLastRect();
            long axisKey = Key(key, index);
            if (HandleLabelDrag(axisRect, axisKey, component, false, out double dragged))
            {
                TextInput(FormatFloat(component), GUILayout.MinWidth(_size));
                component = (float)dragged;
                return true;
            }

            string shown = FormatFloat(component);
            string text = TextInput(shown, GUILayout.MinWidth(_size));
            if (string.Equals(text, shown, StringComparison.Ordinal)) return false;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)) return false;

            component = parsed;
            return true;
        }

        private bool AxisInt(string axis, ref int component, long key, int index)
        {
            GUILayout.Label(axis, _skin.DimLabel, GUILayout.Width(_size * 0.8f), GUILayout.Height(_size));
            Rect axisRect = GUILayoutUtility.GetLastRect();
            long axisKey = Key(key, index);
            if (HandleLabelDrag(axisRect, axisKey, component, true, out double dragged))
            {
                TextInput(component.ToString(CultureInfo.InvariantCulture), GUILayout.MinWidth(_size));
                component = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, dragged));
                return true;
            }

            string shown = component.ToString(CultureInfo.InvariantCulture);
            string text = TextInput(shown, GUILayout.MinWidth(_size));
            if (string.Equals(text, shown, StringComparison.Ordinal)) return false;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return false;

            component = parsed;
            return true;
        }

        // ---------- 오브젝트 참조 ----------

        private bool DrawReference(string label, string tooltip, Type type, ref object value, long key, int depth)
        {
            Object current = value as Object;
            BeginRow(depth, label, tooltip);

            Texture preview = GetPreview(current, out Rect texCoords);
            if (preview)
            {
                Rect thumb = GUILayoutUtility.GetRect(_size, _size, GUILayout.Width(_size), GUILayout.Height(_size));
                if (Event.current.type == EventType.Repaint) GUI.DrawTextureWithTexCoords(thumb, preview, texCoords, true);
            }

            // 에디터의 오브젝트 칸처럼 입력 칸 모양으로 그림. 누르면 고르는 목록을 엶.
            bool pressed = GUILayout.Button(current ? GetObjectLabel(current, type) : GetNoneLabel(type), _skin.TextField, GUILayout.Height(_size),
                GUILayout.ExpandWidth(true));
            Rect field = GUILayoutUtility.GetLastRect();
            if (pressed) OpenReferencePicker(label, type, current, key);

            if (current && GUILayout.Button("→", GUILayout.Width(_size), GUILayout.Height(_size))) _panel.InspectReference(current);
            EndRow();

            return HandleDrop(field, type, ref value);
        }

        /// <summary>하이어라키에서 끌어 온 오브젝트를 이 칸에 놓으면 형식에 맞는 것(그 GameObject 또는 그 컴포넌트)을 넣음.</summary>
        private bool HandleDrop(Rect field, Type type, ref object value)
        {
            if (!_panel.IsDraggingObject) return false;

            Event e = Event.current;
            if (!field.Contains(e.mousePosition)) return false;

            Object candidate = Resolve(_panel.DraggedObject, type);
            if (e.type == EventType.Repaint && candidate) _skin.Fill(field, new Color(0.3f, 0.7f, 0.3f, 0.35f));
            if (e.type != EventType.MouseUp) return false;

            _panel.EndDragObject();
            e.Use();
            if (!candidate) return false;

            value = candidate;
            return true;
        }

        private static Object Resolve(GameObject go, Type type)
        {
            if (!go) return null;
            if (type.IsAssignableFrom(typeof(GameObject))) return go;
            if (typeof(Component).IsAssignableFrom(type) || type.IsInterface) return go.GetComponent(type);
            return null;
        }

        /// <summary>enum 값을 비트로. 음수 값(None = -1, Everything = ~0 등)은 2의 보수 그대로 옮김.</summary>
        private static ulong ToBits(object value)
        {
            switch (Convert.GetTypeCode(value))
            {
                case TypeCode.SByte:
                case TypeCode.Int16:
                case TypeCode.Int32:
                case TypeCode.Int64:
                    return unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture));
                default:
                    return Convert.ToUInt64(value, CultureInfo.InvariantCulture);
            }
        }

        private static Texture GetPreview(Object target, out Rect texCoords)
        {
            texCoords = new Rect(0f, 0f, 1f, 1f);
            if (!target) return null;
            if (target is Texture texture) return texture;
            if (!(target is Sprite sprite) || !sprite.texture) return null;

            Rect r = sprite.textureRect;
            Texture2D t = sprite.texture;
            texCoords = new Rect(r.x / t.width, r.y / t.height, r.width / t.width, r.height / t.height);
            return t;
        }

        private void OpenReferencePicker(string title, Type type, Object current, long key)
        {
            Object[] found = Resources.FindObjectsOfTypeAll(type);
            List<object> values = new List<object>(found.Length + 1) { null };
            List<string> labels = new List<string>(found.Length + 1) { "None" };
            int currentIndex = 0;
            for (int i = 0; i < found.Length; i++)
            {
                Object candidate = found[i];
                if ((candidate.hideFlags & (HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild)) != 0) continue;
                if (candidate == current) currentIndex = values.Count;

                values.Add(candidate);
                labels.Add(GetObjectLabel(candidate, type));
            }

            OpenValueList(title, labels, values.ToArray(), currentIndex, key);
        }

        // ---------- 배열·List ----------

        private bool DrawCollection(string label, string tooltip, Type type, Type element, ref object value, long key, int depth)
        {
            IList list = value as IList;
            bool open = IsExpanded(key, false);
            GUILayout.BeginHorizontal(GUILayout.Height(_size));
            GUILayout.Space(Indent(depth));
            if (Foldout(open)) QueueToggle(key);
            _content.text = label;
            _content.tooltip = tooltip;
            if (GUILayout.Button(_content, _skin.Label, GUILayout.Width(Mathf.Max(_size, _labelWidth - Indent(depth) - _size)), GUILayout.Height(_size))) QueueToggle(key);

            if (list == null)
            {
                GUILayout.Label("Null", _skin.DimLabel, GUILayout.Height(_size));
                if (GUILayout.Button("Create", GUILayout.Width(_size * 3f), GUILayout.Height(_size))) SetPending(key, Resize(null, type, element, 0));
                GUILayout.EndHorizontal();
                return false;
            }

            GUILayout.Label("Size", _skin.DimLabel, GUILayout.Width(_size * 1.6f), GUILayout.Height(_size));
            string shown = list.Count.ToString(CultureInfo.InvariantCulture);
            TextInput(shown);
            GUILayout.EndHorizontal();
            if (_lastInputFocused)
            {
                // 적는 동안에는 크기를 바꾸지 않음("12"를 "15"로 고치다 "1"에서 요소를 잃지 않게). Enter나 다른 곳을 누르면 적용.
                _sizeKey = key;
                _sizeText = _editBuffer;
            }
            else if (_sizeKey == key)
            {
                string text = _sizeText;
                _sizeKey = 0;
                _sizeText = null;
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count >= 0)
                {
                    count = Mathf.Min(count, MaxCollectionSize);
                    // 칸 수가 바뀌므로 다음 Layout 이벤트에 크기를 바꿈(List도 그때 그 자리에서 바꿈).
                    if (count != list.Count) SetPending(key, new PendingResize(list, element, count));
                }
            }

            if (!open) return false;
            if (depth + 1 > NestLimit)
            {
                Row(depth + 1, "...", null);
                return false;
            }

            bool changed = false;
            for (int i = 0; i < list.Count; i++)
            {
                object item = list[i];
                if (!DrawValue(GetElementLabel(i), null, element, ref item, Key(key, i + 1), depth + 1, null)) continue;

                list[i] = item;
                changed = true;
            }

            return changed;
        }

        /// <summary>Layout 이벤트에 적용할 배열·List 크기 바꾸기.</summary>
        private sealed class PendingResize
        {
            public readonly IList List;
            public readonly Type Element;
            public readonly int Count;

            public PendingResize(IList list, Type element, int count)
            {
                List = list;
                Element = element;
                Count = count;
            }
        }

        /// <summary>배열은 새 배열에 복사하고, List는 그 자리에서 늘리거나 줄임. 늘린 칸은 형식의 기본값(구조체·클래스는 새 인스턴스).</summary>
        private static object Resize(IList list, Type type, Type element, int count)
        {
            if (type.IsArray)
            {
                Array array = Array.CreateInstance(element, count);
                int copy = list == null ? 0 : Math.Min(count, list.Count);
                for (int i = 0; i < copy; i++) array.SetValue(list[i], i);
                for (int i = copy; i < count; i++) array.SetValue(CreateDefault(element), i);
                return array;
            }

            IList result = list ?? (IList)Activator.CreateInstance(type);
            while (result.Count > count) result.RemoveAt(result.Count - 1);
            while (result.Count < count) result.Add(CreateDefault(element));
            return result;
        }

        private static object CreateDefault(Type type)
        {
            if (type.IsValueType) return Activator.CreateInstance(type);
            if (type == typeof(string)) return string.Empty;
            if (typeof(Object).IsAssignableFrom(type) || type.IsAbstract || type.IsInterface) return null;

            ConstructorInfo constructor = type.GetConstructor(Type.EmptyTypes);
            return constructor != null ? constructor.Invoke(null) : null;
        }

        // ---------- 펼치는 객체 ----------

        private bool DrawNested(string label, string tooltip, Type type, ref object value, long key, int depth)
        {
            if (value == null)
            {
                BeginRow(depth, label, tooltip);
                GUILayout.Label("Null", _skin.DimLabel, GUILayout.Height(_size));
                if (type.GetConstructor(Type.EmptyTypes) != null && !type.IsAbstract &&
                    GUILayout.Button("Create", GUILayout.Width(_size * 3f), GUILayout.Height(_size)))
                {
                    SetPending(key, CreateDefault(type));
                }

                EndRow();
                return false;
            }

            bool open = IsExpanded(key, false);
            GUILayout.BeginHorizontal(GUILayout.Height(_size));
            GUILayout.Space(Indent(depth));
            if (Foldout(open)) QueueToggle(key);
            _content.text = label;
            _content.tooltip = tooltip;
            if (GUILayout.Button(_content, _skin.Label, GUILayout.Height(_size))) QueueToggle(key);
            GUILayout.EndHorizontal();
            if (!open) return false;

            if (depth + 1 > NestLimit)
            {
                Row(depth + 1, "...", null);
                return false;
            }

            return DrawMembers(value, value.GetType(), key, depth + 1);
        }

        // ---------- 고르기 팝업 ----------

        private void OpenValueList(string title, IReadOnlyList<string> labels, object[] values, int current, long key)
        {
            _listAction = ListAction.SetValue;
            _listKey = key;
            _listValues = values;
            _panel.Popup.OpenList(title, labels, current, _onListPick);
        }

        private void OpenLayerPicker(GameObject go, long key)
        {
            if (_layerLabels == null)
            {
                List<string> labels = new List<string>(32);
                List<object> values = new List<object>(32);
                for (int i = 0; i < 32; i++)
                {
                    string name = LayerMask.LayerToName(i);
                    if (string.IsNullOrEmpty(name)) continue;

                    labels.Add(i.ToString(CultureInfo.InvariantCulture) + ": " + name);
                    values.Add(i);
                }

                _layerLabels = labels.ToArray();
                _layerValues = values.ToArray();
            }

            OpenValueList("Layer", _layerLabels, _layerValues, Array.IndexOf(_layerValues, go.layer), Key(key, 0x4C61));
        }

        private static string GetLayerLabel(int layer)
        {
            string name = LayerMask.LayerToName(layer);
            return string.IsNullOrEmpty(name) ? layer.ToString(CultureInfo.InvariantCulture) : name;
        }

        private void OpenAddComponent(GameObject go)
        {
            if (_componentTypes == null) CollectComponentTypes();

            _listAction = ListAction.AddComponent;
            _addComponentTarget = go;
            _listValues = _componentTypes;
            _panel.Popup.OpenList("Add Component", _componentTypeLabels, -1, _onListPick);
        }

        private void OnListPick(int index)
        {
            if (_listValues == null || index < 0 || index >= _listValues.Length) return;

            if (_listAction == ListAction.AddComponent)
            {
                if (!_addComponentTarget) return;

                try
                {
                    // DisallowMultipleComponent 중복 등으로 더해지지 않으면 null이 오므로 그때는 남기지 않음.
                    if (_addComponentTarget.AddComponent((Type)_listValues[index])) _panel.Report("Added component " + GetTypeName((Type)_listValues[index]) + " to " + _panel.GetPath(_addComponentTarget.transform));
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }

                return;
            }

            SetPending(_listKey, _listValues[index]);
        }

        /// <summary>불러온 어셈블리의 추상이 아닌 공개 Component 형식을 모아 이름순으로 둠. 처음 열 때 한 번만 함.</summary>
        private static void CollectComponentTypes()
        {
            List<Type> types = new List<Type>(1024);
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type[] assemblyTypes;
                try
                {
                    assemblyTypes = assemblies[i].GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    assemblyTypes = e.Types;
                }

                for (int j = 0; j < assemblyTypes.Length; j++)
                {
                    Type type = assemblyTypes[j];
                    if (type == null || type.IsAbstract || type.ContainsGenericParameters || !type.IsVisible) continue;
                    if (!typeof(Component).IsAssignableFrom(type) || typeof(Transform).IsAssignableFrom(type)) continue;

                    types.Add(type);
                }
            }

            types.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));
            _componentTypes = new object[types.Count];
            _componentTypeLabels = new string[types.Count];
            for (int i = 0; i < types.Count; i++)
            {
                _componentTypes[i] = types[i];
                _componentTypeLabels[i] = types[i].FullName;
            }
        }

        // ---------- 줄·입력 도우미 ----------

        /// <summary>들여쓰기와 이름 칸을 그리고 이름 칸의 자리를 돌려줌(Layout 이벤트에서는 의미 없음).</summary>
        /// <summary>로그에 쓰는 멤버 주인 이름. 컴포넌트는 "오브젝트 이름.형식 이름".</summary>
        private string OwnerName(object owner)
        {
            if (owner is Component component) return component ? component.gameObject.name + "." + GetTypeName(component.GetType()) : "(destroyed)";
            if (owner is Object unityObject) return unityObject ? unityObject.name : "(destroyed)";
            return owner != null ? GetTypeName(owner.GetType()) : "null";
        }

        /// <summary>로그에 쓰는 값 글자. Unity 오브젝트는 이름, 문자열은 따옴표로 묶음.</summary>
        private static string DescribeValue(object value)
        {
            switch (value)
            {
                case null: return "null";
                case Object unityObject: return unityObject ? unityObject.name + " (" + unityObject.GetType().Name + ")" : "None";
                case string text: return "\"" + text + "\"";
                case IFormattable formattable: return formattable.ToString(null, CultureInfo.InvariantCulture);
                case ICollection collection: return value.GetType().Name + " (" + collection.Count.ToString(CultureInfo.InvariantCulture) + ")";
                default: return value.ToString();
            }
        }

        /// <summary>내용 왼쪽·오른쪽 여백.</summary>
        private float Inset => Mathf.Round(_size * 0.2f);

        /// <summary>접기 화살표 버튼(한 줄 높이 정사각형). 눌렸으면 true.</summary>
        private bool Foldout(bool open)
        {
            Rect rect = GUILayoutUtility.GetRect(_size, _size, GUILayout.Width(_size), GUILayout.Height(_size));
            return _skin.FoldoutButton(rect, open);
        }

        /// <summary>체크박스(한 줄 높이 정사각형 자리). 바뀐 값을 돌려줌.</summary>
        private bool Checkbox(bool value)
        {
            Rect rect = GUILayoutUtility.GetRect(_size, _size, GUILayout.Width(_size), GUILayout.Height(_size));
            return _skin.DrawCheckbox(rect, value);
        }

        /// <summary>에디터의 고르는 칸(글자 왼쪽, 오른쪽에 ▼). 눌렸으면 true.</summary>
        private bool PopupButton(string text, params GUILayoutOption[] options)
        {
            GUIStyle style = _skin.Popup ?? _skin.Button;
            bool clicked = options.Length > 0
                ? GUILayout.Button(text, style, options)
                : GUILayout.Button(text, style, GUILayout.Height(_size));
            if (_skin.ArrowDown && Event.current.type == EventType.Repaint)
            {
                Rect field = GUILayoutUtility.GetLastRect();
                _skin.DrawArrow(new Rect(field.xMax - _size * 0.65f, field.y, _size * 0.6f, field.height), true, DebugGui.EditorText);
            }

            return clicked;
        }

        /// <summary>컴포넌트 사이 가로선.</summary>
        private void Separator()
        {
            Rect line = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true), GUILayout.Height(1f));
            if (_skin.LineTexture && Event.current.type == EventType.Repaint) GUI.DrawTexture(line, _skin.LineTexture);
        }

        private Rect BeginRow(int depth, string label, string tooltip)
        {
            float indent = Indent(depth);
            GUILayout.BeginHorizontal(GUILayout.Height(_size));
            GUILayout.Space(indent);
            _content.text = label;
            _content.tooltip = tooltip;
            GUILayout.Label(_content, _skin.Label, GUILayout.Width(Mathf.Max(_size, _labelWidth - indent)), GUILayout.Height(_size));
            return GUILayoutUtility.GetLastRect();
        }

        private void EndRow()
        {
            GUILayout.Space(Inset);
            GUILayout.EndHorizontal();
        }

        private void Row(int depth, string label, string value)
        {
            BeginRow(depth, label, null);
            if (value != null) GUILayout.Label(value, _skin.DimLabel, GUILayout.Height(_size));
            EndRow();
        }

        private float Indent(int depth) => Inset + depth * _size * 0.6f;

        /// <summary>
        /// 글자 입력 칸. 포커스를 가진 칸은 적는 중인 글(버퍼)을 보여 주어, "1."처럼 아직 숫자가 아닌 글도 지워지지 않게 함.
        /// </summary>
        private string TextInput(string current, params GUILayoutOption[] options)
        {
            string name = FieldNames[_fieldIndex % FieldNameCount];
            _fieldIndex++;
            bool focused = string.Equals(name, _focusedName, StringComparison.Ordinal);
            _lastInputFocused = focused;
            string shown = current;
            if (focused)
            {
                if (!string.Equals(_editName, name, StringComparison.Ordinal))
                {
                    _editName = name;
                    _editBuffer = current;
                }

                shown = _editBuffer;
            }

            EventType typeBefore = Event.current.type;
            int hotBefore = GUIUtility.hotControl;
            GUI.SetNextControlName(name);
            string result = options.Length > 0
                ? GUILayout.TextField(shown, _skin.TextField, options)
                : GUILayout.TextField(shown, _skin.TextField, GUILayout.Height(_size));
            DebugGui.ReleaseDragIfCaptured(typeBefore, hotBefore);
            if (!focused) return result;

            _editBuffer = result;
            // 버퍼가 바뀌지 않았으면 원래 값을 돌려주어, 다른 곳에서 바뀐 값을 덮어쓰지 않게 함.
            return string.Equals(result, shown, StringComparison.Ordinal) ? current : result;
        }

        /// <summary>Enter·Esc로 입력 칸에서 빠져나옴.</summary>
        private void HandleEditKeys(Event e)
        {
            if (!IsEditingText || e.type != EventType.KeyDown) return;
            if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter && e.keyCode != KeyCode.Escape) return;

            GUI.FocusControl(null);
            e.Use();
        }

        private static long Key(long parent, int salt)
        {
            unchecked
            {
                return (parent * 1099511628211L) ^ salt;
            }
        }

        private string GetTypeName(Type type)
        {
            if (_typeNames.TryGetValue(type, out string name)) return name;

            name = InspectorMembers.ToTitleCase(type.Name);
            _typeNames[type] = name;
            return name;
        }

        private string GetNoneLabel(Type type) => "None (" + GetTypeName(type) + ")";

        private string GetObjectLabel(Object target, Type fieldType)
        {
            if (!target) return GetNoneLabel(fieldType);

            int id = target.GetInstanceID();
            if (_objectLabels.TryGetValue(id, out string label)) return label;

            string objectName = target is Component component ? component.gameObject.name : target.name;
            label = objectName + " (" + GetTypeName(target.GetType()) + ")";
            _objectLabels[id] = label;
            return label;
        }

        private static string GetElementLabel(int index)
        {
            while (ElementLabels.Count <= index) ElementLabels.Add("Element " + ElementLabels.Count.ToString(CultureInfo.InvariantCulture));
            return ElementLabels[index];
        }

        private static string[] CreateFieldNames()
        {
            string[] names = new string[FieldNameCount];
            for (int i = 0; i < names.Length; i++) names[i] = FieldNamePrefix + i.ToString(CultureInfo.InvariantCulture);
            return names;
        }

        // ---------- 숫자 ----------

        private static bool IsNumber(Type type)
        {
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                case TypeCode.Single:
                case TypeCode.Double:
                case TypeCode.Decimal:
                    return !type.IsEnum;
                default:
                    return false;
            }
        }

        private static bool IsInteger(Type type)
        {
            TypeCode code = Type.GetTypeCode(type);
            return code != TypeCode.Single && code != TypeCode.Double && code != TypeCode.Decimal;
        }

        private static double ToDouble(object value)
        {
            return value == null ? 0d : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }

        /// <summary>double을 형식의 범위로 자르고 그 형식으로 바꿈.</summary>
        private static object FromDouble(double number, Type type)
        {
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.SByte: return (sbyte)Clamp(number, sbyte.MinValue, sbyte.MaxValue);
                case TypeCode.Byte: return (byte)Clamp(number, byte.MinValue, byte.MaxValue);
                case TypeCode.Int16: return (short)Clamp(number, short.MinValue, short.MaxValue);
                case TypeCode.UInt16: return (ushort)Clamp(number, ushort.MinValue, ushort.MaxValue);
                case TypeCode.Int32: return (int)Clamp(number, int.MinValue, int.MaxValue);
                case TypeCode.UInt32: return (uint)Clamp(number, uint.MinValue, uint.MaxValue);
                case TypeCode.Int64: return (long)Clamp(number, long.MinValue, long.MaxValue);
                case TypeCode.UInt64: return (ulong)Clamp(number, ulong.MinValue, ulong.MaxValue);
                case TypeCode.Single: return (float)number;
                case TypeCode.Decimal: return (decimal)number;
                default: return number;
            }
        }

        private static double Clamp(double value, double min, double max) => Math.Round(Math.Max(min, Math.Min(max, value)));

        private static bool TryParseNumber(string text, Type type, out object result)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            const NumberStyles i = NumberStyles.Integer;
            const NumberStyles f = NumberStyles.Float;
            result = null;
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.SByte: { bool ok = sbyte.TryParse(text, i, c, out sbyte v); result = v; return ok; }
                case TypeCode.Byte: { bool ok = byte.TryParse(text, i, c, out byte v); result = v; return ok; }
                case TypeCode.Int16: { bool ok = short.TryParse(text, i, c, out short v); result = v; return ok; }
                case TypeCode.UInt16: { bool ok = ushort.TryParse(text, i, c, out ushort v); result = v; return ok; }
                case TypeCode.Int32: { bool ok = int.TryParse(text, i, c, out int v); result = v; return ok; }
                case TypeCode.UInt32: { bool ok = uint.TryParse(text, i, c, out uint v); result = v; return ok; }
                case TypeCode.Int64: { bool ok = long.TryParse(text, i, c, out long v); result = v; return ok; }
                case TypeCode.UInt64: { bool ok = ulong.TryParse(text, i, c, out ulong v); result = v; return ok; }
                case TypeCode.Single: { bool ok = float.TryParse(text, f, c, out float v); result = v; return ok; }
                case TypeCode.Double: { bool ok = double.TryParse(text, f, c, out double v); result = v; return ok; }
                case TypeCode.Decimal: { bool ok = decimal.TryParse(text, f, c, out decimal v); result = v; return ok; }
                default: return false;
            }
        }

        private static string FormatNumber(object value)
        {
            if (value is float single) return FormatFloat(single);
            return value is IFormattable formattable ? formattable.ToString(null, CultureInfo.InvariantCulture) : "0";
        }

        private static string FormatFloat(float value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

        private sealed class EnumInfo
        {
            public string[] Names;
            public object[] Values;
            public ulong[] Bits;
            public bool Flags;
        }
    }
}
