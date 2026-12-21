using System;
using System.Collections.Generic;
using UnityEngine;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 런타임 인스펙터의 팝업 창(목록에서 고르기, 플래그 켜고 끄기, 색 고르기). 한 번에 하나만 열림.
    /// GUI.ModalWindow로 그려 팝업이 열린 동안 아래 칸이 눌리지 않음. Close 버튼이나 Esc로 닫음.
    /// </summary>
    internal sealed class InspectorPopup
    {
        private const string SearchControlName = "HuliacDev.Inspector.PopupSearch";
        private const string HexControlName = "HuliacDev.Inspector.PopupHex";
        private const int WindowId = 0x48554C;
        private const int SvTextureSize = 32;
        private const int HueTextureHeight = 64;

        private readonly List<int> _filtered = new List<int>();
        private readonly GUI.WindowFunction _windowFunction;
        private readonly Color32[] _svPixels = new Color32[SvTextureSize * SvTextureSize];
        private IReadOnlyList<string> _labels;
        private Action<int> _onPick;
        private Func<int, bool> _isChecked;
        private Action<int> _onToggle;
        private Action<Color> _onColor;
        private DebugGuiSkin _skin;
        private Texture2D _svTexture;
        private Texture2D _hueTexture;
        private string _title = string.Empty;
        private string _search = string.Empty;
        private string _hex = string.Empty;
        private Vector2 _scroll;
        private Rect _windowRect;
        private Color _color;
        private Color _originalColor;
        private float _hue;
        private float _saturation;
        private float _value;
        private float _svHue = -1f;
        private int _current;
        private Mode _mode;
        private bool _focusSearch;
        private bool _editingText;

        private enum Mode
        {
            Closed,
            List,
            Flags,
            Color
        }

        public InspectorPopup()
        {
            _windowFunction = DrawWindow;
        }

        public bool IsOpen => _mode != Mode.Closed;

        /// <summary>팝업의 글자 입력 칸(검색, 색 코드)에 적는 중인지.</summary>
        public bool IsEditingText => IsOpen && _editingText;

        /// <summary>목록에서 하나를 고르는 팝업을 엶. 고르면 onPick(목록 번호)을 부르고 닫음.</summary>
        public void OpenList(string title, IReadOnlyList<string> labels, int current, Action<int> onPick)
        {
            Open(Mode.List, title);
            _labels = labels;
            _current = current;
            _onPick = onPick;
            _focusSearch = true;
            RebuildFilter();
        }

        /// <summary>여러 개를 켜고 끄는 팝업(플래그 enum)을 엶. 누를 때마다 onToggle(목록 번호)을 부름.</summary>
        public void OpenFlags(string title, IReadOnlyList<string> labels, Func<int, bool> isChecked, Action<int> onToggle)
        {
            Open(Mode.Flags, title);
            _labels = labels;
            _isChecked = isChecked;
            _onToggle = onToggle;
            RebuildFilter();
        }

        /// <summary>색 고르기 팝업을 엶. 바뀔 때마다 onColor를 부름.</summary>
        public void OpenColor(string title, Color color, Action<Color> onColor)
        {
            Open(Mode.Color, title);
            _color = color;
            _originalColor = color;
            _onColor = onColor;
            Color.RGBToHSV(color, out _hue, out _saturation, out _value);
            _hex = ColorUtility.ToHtmlStringRGBA(color);
        }

        public void Close()
        {
            _mode = Mode.Closed;
            _labels = null;
            _onPick = null;
            _isChecked = null;
            _onToggle = null;
            _onColor = null;
            _editingText = false;
            GUIUtility.keyboardControl = 0;
        }

        public void Dispose()
        {
            if (_svTexture) UnityEngine.Object.Destroy(_svTexture);
            if (_hueTexture) UnityEngine.Object.Destroy(_hueTexture);
        }

        /// <summary>열려 있으면 area 가운데에 팝업 창을 그림. OnGUI 안에서 가장 나중에 부름.</summary>
        public void Draw(Rect area, DebugGuiSkin skin)
        {
            if (!IsOpen) return;

            _skin = skin;
            float width = Mathf.Min(area.width * 0.92f, skin.Size * 18f);
            float height = _mode == Mode.Color ? Mathf.Min(area.height * 0.9f, skin.Size * 14f) : area.height * 0.8f;
            _windowRect = new Rect(area.x + (area.width - width) * 0.5f, area.y + (area.height - height) * 0.5f, width, height);
            GUI.ModalWindow(WindowId, _windowRect, _windowFunction, string.Empty);
        }

        private void Open(Mode mode, string title)
        {
            Close();
            _mode = mode;
            _title = title ?? string.Empty;
            _search = string.Empty;
            _scroll = Vector2.zero;
        }

        private void DrawWindow(int id)
        {
            if (_skin == null) return;

            GUI.skin = _skin.Skin;
            float size = _skin.Size;
            Rect inner = new Rect(0f, 0f, _windowRect.width, _windowRect.height);
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                e.Use();
                Close();
                return;
            }

            GUI.Label(new Rect(0f, 0f, inner.width - size * 3f, size), _title, _skin.BoldLabel);
            if (GUI.Button(new Rect(inner.width - size * 3f, 0f, size * 3f, size), "Close"))
            {
                Close();
                return;
            }

            Rect body = new Rect(0f, size * 1.2f, inner.width, inner.height - size * 1.2f);
            switch (_mode)
            {
                case Mode.List:
                case Mode.Flags:
                    DrawList(body, size);
                    break;
                case Mode.Color:
                    DrawColor(body, size);
                    break;
            }
        }

        // ---------- 목록 ----------

        private void DrawList(Rect body, float size)
        {
            Rect searchRect = new Rect(body.x, body.y, body.width, size);
            GUI.SetNextControlName(SearchControlName);
            string next = GUI.TextField(searchRect, _search);
            if (_search.Length == 0 && GUI.GetNameOfFocusedControl() != SearchControlName) GUI.Label(searchRect, "Search", _skin.DimLabel);
            if (_focusSearch && Event.current.type == EventType.Repaint)
            {
                _focusSearch = false;
                GUI.FocusControl(SearchControlName);
            }

            _editingText = GUI.GetNameOfFocusedControl() == SearchControlName;
            if (!string.Equals(next, _search, StringComparison.Ordinal))
            {
                _search = next;
                _scroll = Vector2.zero;
                RebuildFilter();
            }

            Rect listRect = new Rect(body.x, searchRect.yMax + 2f, body.width, body.yMax - searchRect.yMax - 2f);
            float barWidth = _skin.Skin.verticalScrollbar.fixedWidth;
            float contentHeight = _filtered.Count * size;
            float width = listRect.width - (contentHeight > listRect.height ? barWidth : 0f);
            DebugGui.HandleDragScroll(listRect, WindowId, ref _scroll, false, true);
            _scroll = GUI.BeginScrollView(listRect, _scroll, new Rect(0f, 0f, width, contentHeight), false, false);
            int first = Mathf.Max(0, Mathf.FloorToInt(_scroll.y / size));
            int last = Mathf.Min(_filtered.Count, first + Mathf.CeilToInt(listRect.height / size) + 1);
            for (int i = first; i < last && IsOpen; i++)
            {
                int index = _filtered[i];
                Rect row = new Rect(0f, i * size, width, size);
                bool on = _mode == Mode.Flags ? _isChecked(index) : index == _current;
                if (GUI.Button(row, _labels[index], on ? _skin.ActiveButton : _skin.Button)) Pick(index);
            }

            GUI.EndScrollView();
        }

        private void Pick(int index)
        {
            if (_mode == Mode.Flags)
            {
                _onToggle?.Invoke(index);
                return;
            }

            Action<int> onPick = _onPick;
            Close();
            onPick?.Invoke(index);
        }

        private void RebuildFilter()
        {
            _filtered.Clear();
            if (_labels == null) return;

            for (int i = 0; i < _labels.Count; i++)
            {
                if (_search.Length == 0 || _labels[i].IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0) _filtered.Add(i);
            }
        }

        // ---------- 색 ----------

        private void DrawColor(Rect body, float size)
        {
            EnsureColorTextures();
            float pickerSize = Mathf.Min(body.width - size * 2f, size * 6f);
            Rect sv = new Rect(body.x, body.y, pickerSize, pickerSize);
            Rect hue = new Rect(sv.xMax + size * 0.4f, body.y, size, pickerSize);
            GUI.DrawTexture(sv, _svTexture, ScaleMode.StretchToFill, false);
            GUI.DrawTexture(hue, _hueTexture, ScaleMode.StretchToFill, false);
            _skin.Fill(new Rect(sv.x + _saturation * sv.width - 2f, sv.y + (1f - _value) * sv.height - 2f, 5f, 5f), Color.white);
            _skin.Fill(new Rect(hue.x, hue.y + (1f - _hue) * hue.height - 1f, hue.width, 3f), Color.white);

            // 색 영역과 색상 막대는 끄는 동안 바로 반영하고 알림(ApplyHsv).
            HandleSvInput(sv);
            HandleHueInput(hue);

            Rect preview = new Rect(hue.xMax + size * 0.4f, body.y, Mathf.Max(size, body.xMax - hue.xMax - size * 0.4f), size * 2f);
            DrawSwatch(new Rect(preview.x, preview.y, preview.width, size), _originalColor);
            DrawSwatch(new Rect(preview.x, preview.y + size, preview.width, size), _color);

            float y = sv.yMax + size * 0.4f;
            bool changed = ChannelSlider(ref y, body, size, "R", ref _color.r);
            changed |= ChannelSlider(ref y, body, size, "G", ref _color.g);
            changed |= ChannelSlider(ref y, body, size, "B", ref _color.b);
            bool alphaChanged = ChannelSlider(ref y, body, size, "A", ref _color.a);
            if (changed) Color.RGBToHSV(_color, out _hue, out _saturation, out _value);

            GUI.Label(new Rect(body.x, y, size * 2f, size), "Hex", _skin.Label);
            GUI.SetNextControlName(HexControlName);
            string hex = GUI.TextField(new Rect(body.x + size * 2f, y, body.width - size * 2f, size), _hex);
            _editingText = GUI.GetNameOfFocusedControl() == HexControlName;
            if (!string.Equals(hex, _hex, StringComparison.Ordinal))
            {
                _hex = hex;
                if (ColorUtility.TryParseHtmlString("#" + hex.TrimStart('#'), out Color parsed))
                {
                    _color = parsed;
                    Color.RGBToHSV(_color, out _hue, out _saturation, out _value);
                    _onColor?.Invoke(_color);
                }

                return;
            }

            if (changed || alphaChanged)
            {
                _hex = ColorUtility.ToHtmlStringRGBA(_color);
                _onColor?.Invoke(_color);
            }
        }

        private bool ChannelSlider(ref float y, Rect body, float size, string label, ref float channel)
        {
            GUI.Label(new Rect(body.x, y, size * 2f, size), label, _skin.Label);
            float next = GUI.HorizontalSlider(new Rect(body.x + size * 2f, y, body.width - size * 5f, size), channel, 0f, 1f);
            GUI.Label(new Rect(body.xMax - size * 3f, y, size * 3f, size), Mathf.RoundToInt(next * 255f).ToString(), _skin.Label);
            y += size * 1.1f;
            if (Mathf.Abs(next - channel) < 0.0001f) return false;

            channel = next;
            return true;
        }

        private void DrawSwatch(Rect rect, Color color)
        {
            _skin.Fill(rect, new Color(color.r, color.g, color.b, 1f));
            float alphaHeight = Mathf.Max(2f, rect.height * 0.2f);
            _skin.Fill(new Rect(rect.x, rect.yMax - alphaHeight, rect.width, alphaHeight), Color.black);
            _skin.Fill(new Rect(rect.x, rect.yMax - alphaHeight, rect.width * color.a, alphaHeight), Color.white);
        }

        private void HandleSvInput(Rect sv)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (!DragArea(sv, control, out Vector2 local)) return;

            _saturation = Mathf.Clamp01(local.x);
            _value = 1f - Mathf.Clamp01(local.y);
            ApplyHsv();
        }

        private void HandleHueInput(Rect hue)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (!DragArea(hue, control, out Vector2 local)) return;

            _hue = 1f - Mathf.Clamp01(local.y);
            ApplyHsv();
        }

        /// <summary>HSV를 바꾼 뒤 알파를 지켜 RGB에 반영하고 알림.</summary>
        private void ApplyHsv()
        {
            float alpha = _color.a;
            _color = Color.HSVToRGB(_hue, _saturation, _value);
            _color.a = alpha;
            _hex = ColorUtility.ToHtmlStringRGBA(_color);
            _onColor?.Invoke(_color);
        }

        /// <summary>영역을 누르거나 끄는 동안 영역 안의 0~1 위치를 돌려줌.</summary>
        private static bool DragArea(Rect area, int control, out Vector2 local)
        {
            Event e = Event.current;
            local = Vector2.zero;
            switch (e.GetTypeForControl(control))
            {
                case EventType.MouseDown:
                    if (e.button != 0 || !area.Contains(e.mousePosition)) return false;

                    GUIUtility.hotControl = control;
                    DebugGui.CancelDragScroll();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != control) return false;
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != control) return false;

                    GUIUtility.hotControl = 0;
                    break;
                default:
                    return false;
            }

            local = new Vector2((e.mousePosition.x - area.x) / area.width, (e.mousePosition.y - area.y) / area.height);
            e.Use();
            return true;
        }

        private void EnsureColorTextures()
        {
            if (!_hueTexture)
            {
                _hueTexture = new Texture2D(1, HueTextureHeight, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp
                };
                for (int y = 0; y < HueTextureHeight; y++)
                {
                    _hueTexture.SetPixel(0, y, Color.HSVToRGB(y / (HueTextureHeight - 1f), 1f, 1f));
                }

                _hueTexture.Apply(false, false);
            }

            if (!_svTexture)
            {
                _svTexture = new Texture2D(SvTextureSize, SvTextureSize, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp
                };
                _svHue = -1f;
            }

            if (Mathf.Abs(_svHue - _hue) < 0.001f) return;

            // 텍스처의 y는 아래에서 위로 커지므로 위쪽이 밝음(value 1).
            _svHue = _hue;
            for (int y = 0; y < SvTextureSize; y++)
            {
                float value = y / (SvTextureSize - 1f);
                for (int x = 0; x < SvTextureSize; x++)
                {
                    _svPixels[y * SvTextureSize + x] = Color.HSVToRGB(_hue, x / (SvTextureSize - 1f), value);
                }
            }

            _svTexture.SetPixels32(_svPixels);
            _svTexture.Apply(false, false);
        }
    }
}
