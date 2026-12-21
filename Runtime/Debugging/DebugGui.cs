using System.Collections.Generic;
using UnityEngine;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 로그 뷰어와 런타임 인스펙터가 함께 쓰는 IMGUI 도우미. 단색 텍스처, 크기에 맞춘 스킨, 끌어서 스크롤하기,
    /// 글자 입력 칸에 적는 중인지(<see cref="IsEditingText"/>)를 맡음. 이미지 에셋 없이 코드로만 그림.
    /// </summary>
    public static class DebugGui
    {
        /// <summary>끌기로 보고 클릭을 무시하기 시작하는 이동 거리(픽셀).</summary>
        private const float DragThreshold = 8f;

        // 로그 뷰어 배경과 줄은 예전 Reporter 이미지(even_log·odd_log)와 같은 알파(163/255 ≈ 0.64)로 뒤 화면이 비치게 함.
        // 줄은 배경 위에 겹쳐 그려지므로 줄이 있는 자리는 합쳐 약 0.87이 됨. 짝수·홀수 줄은 밝기 차이를 예전처럼 약 0.07로 둠.
        public static readonly Color Background = new Color(0.11f, 0.11f, 0.12f, 0.64f);
        public static readonly Color RowEven = new Color(0.15f, 0.15f, 0.16f, 0.64f);
        public static readonly Color RowOdd = new Color(0.22f, 0.22f, 0.23f, 0.64f);
        public static readonly Color Bar = new Color(0.23f, 0.23f, 0.25f, 1f);
        public static readonly Color Active = new Color(0.22f, 0.42f, 0.7f, 1f);
        public static readonly Color Selected = new Color(0.17f, 0.36f, 0.62f, 1f);
        public static readonly Color Text = new Color(0.88f, 0.88f, 0.88f, 1f);
        public static readonly Color DimText = new Color(0.55f, 0.55f, 0.58f, 1f);
        public static readonly Color LogColor = new Color(0.78f, 0.78f, 0.8f, 1f);
        public static readonly Color WarningColor = new Color(1f, 0.8f, 0.25f, 1f);
        public static readonly Color ErrorColor = new Color(1f, 0.35f, 0.3f, 1f);
        public static readonly Color FpsColor = new Color(0.35f, 0.85f, 0.4f, 1f);
        public static readonly Color MemoryColor = new Color(0.35f, 0.65f, 1f, 1f);

        // 런타임 인스펙터가 쓰는 Unity 에디터(어두운 테마) 색.
        internal static readonly Color EditorBackground = new Color(0.22f, 0.22f, 0.22f, 1f);
        internal static readonly Color EditorHeader = new Color(0.243f, 0.243f, 0.243f, 1f);
        internal static readonly Color EditorTab = new Color(0.157f, 0.157f, 0.157f, 1f);
        internal static readonly Color EditorField = new Color(0.165f, 0.165f, 0.165f, 1f);
        internal static readonly Color EditorFieldBorder = new Color(0.13f, 0.13f, 0.13f, 1f);
        internal static readonly Color EditorFocusBorder = new Color(0.23f, 0.47f, 0.73f, 1f);
        internal static readonly Color EditorButton = new Color(0.345f, 0.345f, 0.345f, 1f);
        internal static readonly Color EditorButtonHover = new Color(0.4f, 0.4f, 0.4f, 1f);
        internal static readonly Color EditorButtonBorder = new Color(0.19f, 0.19f, 0.19f, 1f);
        internal static readonly Color EditorLine = new Color(0.1f, 0.1f, 0.1f, 1f);
        internal static readonly Color EditorSelected = new Color(0.17f, 0.36f, 0.53f, 1f);
        internal static readonly Color EditorActive = new Color(0.23f, 0.45f, 0.7f, 1f);
        internal static readonly Color EditorText = new Color(0.82f, 0.82f, 0.82f, 1f);
        internal static readonly Color EditorDimText = new Color(0.55f, 0.55f, 0.55f, 1f);
        internal static readonly Color EditorCheck = new Color(0.86f, 0.86f, 0.86f, 1f);

        // 끌기 상태. 한 번에 한 곳만 끌 수 있으므로 정적으로 둠.
        private static Vector2 _dragStart;
        private static int _dragOwner;
        private static bool _dragMoved;
        private static int _editingOwners;

        /// <summary>
        /// 로그 뷰어·인스펙터의 글자 입력 칸에 적는 중인지. 한 글자 단축키(D, I 등)가 적는 글자와 함께 실행되지 않게
        /// <see cref="HuliacDev.UI.TextInputFocus.IsTyping"/> 이 함께 확인함.
        /// </summary>
        public static bool IsEditingText => _editingOwners != 0;

        /// <summary>마지막 끌기가 클릭으로 보기 어려울 만큼 움직였는지. 끌어서 스크롤한 뒤 손을 뗄 때 항목이 골라지지 않게 함.</summary>
        public static bool WasDragged => _dragMoved;

        /// <summary>색 하나로 채운 1×1 텍스처를 만듦. 만든 쪽이 파괴함.</summary>
        public static Texture2D CreateTexture(Color color)
        {
            Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point
            };
            texture.SetPixel(0, 0, color);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>가운데를 fill로, 가장자리 1픽셀을 border로 칠한 3×3 텍스처. GUIStyle.border를 1로 두고 늘려 씀. 만든 쪽이 파괴함.</summary>
        internal static Texture2D CreateBorderTexture(Color fill, Color border)
        {
            Texture2D texture = new Texture2D(3, 3, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            Color32[] pixels = new Color32[9];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = border;
            pixels[4] = fill;
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>
        /// 체크박스 그림(32×32). check면 안에 체크 표시를 그림. 만든 쪽이 파괴함.
        /// </summary>
        internal static Texture2D CreateCheckboxTexture(Color fill, Color border, Color mark, bool check)
        {
            const int n = 32;
            Texture2D texture = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            Color32[] pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    bool edge = x < 2 || y < 2 || x >= n - 2 || y >= n - 2;
                    Color color = edge ? border : fill;
                    // 체크 표시: (7,15)→(13,9)→(25,22) 두 선분(아래가 y=0). 선분까지 거리가 2.2 안이면 칠함.
                    if (check && !edge && (Distance(x, y, 7f, 15f, 13f, 9f) < 2.2f || Distance(x, y, 13f, 9f, 25f, 22f) < 2.2f)) color = mark;
                    pixels[y * n + x] = color;
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>펼치기 화살표(흰 삼각형, 32×32). down이면 아래, 아니면 오른쪽을 가리킴. GUI.color로 색을 입혀 씀. 만든 쪽이 파괴함.</summary>
        internal static Texture2D CreateArrowTexture(bool down)
        {
            const int n = 32;
            Texture2D texture = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            Color32[] pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    // 아래 방향: 위 변 y=22(가로 8~24)에서 꼭짓점 (16,10)으로. 오른쪽 방향은 x와 y를 바꿔 같은 모양을 돌림.
                    float u = down ? x : 31 - y;
                    float v = down ? y : x;
                    float half = (v - 10f) * (8f / 12f);
                    bool inside = down
                        ? v >= 10f && v <= 22f && Mathf.Abs(u - 16f) <= half
                        : v >= 10f && v <= 22f && Mathf.Abs(u - 16f) <= (22f - v) * (8f / 12f);
                    pixels[y * n + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static float Distance(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax;
            float dy = by - ay;
            float t = Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy));
            float ex = px - (ax + dx * t);
            float ey = py - (ay + dy * t);
            return Mathf.Sqrt(ex * ex + ey * ey);
        }

        /// <summary>
        /// 글자 입력 칸을 쓰는 곳(owner 비트)이 적는 중인지 알림. 적는 중이 아니게 되거나 그 화면이 꺼지면 false로 알려야 함.
        /// </summary>
        public static void SetEditing(int ownerBit, bool editing)
        {
            if (editing) _editingOwners |= ownerBit;
            else _editingOwners &= ~ownerBit;
        }

        /// <summary>
        /// 끌어서 스크롤하기를 멈춤. 슬라이더·글자 입력 칸·값 끌기처럼 마우스를 직접 쓰는 칸을 누른 직후 부름.
        /// </summary>
        public static void CancelDragScroll()
        {
            _dragOwner = 0;
            _dragMoved = false;
        }

        /// <summary>
        /// 방금 그린 칸이 이번 누름으로 마우스를 잡았으면(hotControl이 바뀜) 끌어서 스크롤하기를 멈춤.
        /// 슬라이더·글자 입력 칸을 그린 뒤 그리기 전 hotControl과 함께 부름.
        /// </summary>
        public static void ReleaseDragIfCaptured(EventType typeBefore, int hotBefore)
        {
            if (typeBefore == EventType.MouseDown && GUIUtility.hotControl != 0 && GUIUtility.hotControl != hotBefore)
            {
                CancelDragScroll();
            }
        }

        /// <summary>
        /// GUI 좌표의 사각형을 화면 좌표로 바꿈. GUIToScreenPoint는 GUI.matrix 배율까지 적용하므로 크기를 그대로 두면 안 되고
        /// 두 모서리를 모두 바꿔야 함(배율이 1이 아닌 해상도에서 클릭 영역이 어긋남).
        /// </summary>
        public static Rect GUIToScreenRect(Rect rect)
        {
            Vector2 min = GUIUtility.GUIToScreenPoint(rect.min);
            Vector2 max = GUIUtility.GUIToScreenPoint(rect.max);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>
        /// 영역 안에서 누른 채 끌면 offset을 움직임(터치 화면용). 휠 스크롤은 GUI 스크롤 뷰가 맡음.
        /// 스크롤하는 방향의 스크롤바 자리(현재 스킨의 스크롤바 굵기)에서 누른 것은 스크롤바가 맡도록 건너뜀.
        /// 스크롤바를 그리지 않는 영역은 hasScrollbar를 false로 주어 영역 전체에서 끌게 함.
        /// 반환값이 true면 이번 이벤트를 끌기로 썼으므로 그 위의 버튼이 눌리지 않음.
        /// </summary>
        public static bool HandleDragScroll(Rect area, int owner, ref Vector2 offset, bool horizontal, bool vertical, bool hasScrollbar = true)
        {
            Event e = Event.current;
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (e.button == 0 && area.Contains(e.mousePosition) &&
                        !(hasScrollbar && IsOnScrollbar(area, e.mousePosition, horizontal, vertical)))
                    {
                        _dragOwner = owner;
                        _dragStart = e.mousePosition;
                        _dragMoved = false;
                    }

                    return false;
                case EventType.MouseDrag:
                    if (_dragOwner != owner) return false;
                    if (!_dragMoved && (e.mousePosition - _dragStart).sqrMagnitude < DragThreshold * DragThreshold) return false;

                    _dragMoved = true;
                    if (horizontal) offset.x = Mathf.Max(0f, offset.x - e.delta.x);
                    if (vertical) offset.y = Mathf.Max(0f, offset.y - e.delta.y);
                    e.Use();
                    return true;
                case EventType.MouseUp:
                    if (_dragOwner != owner) return false;

                    _dragOwner = 0;
                    if (!_dragMoved) return false;

                    // 끌기를 마친 손 떼기는 버튼 클릭으로 보지 않음. 이 영역 버튼이 눌린 상태도 풀어 줌.
                    _dragMoved = false;
                    GUIUtility.hotControl = 0;
                    e.Use();
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsOnScrollbar(Rect area, Vector2 position, bool horizontal, bool vertical)
        {
            return (vertical && position.x >= area.xMax - GUI.skin.verticalScrollbar.fixedWidth) ||
                   (horizontal && position.y >= area.yMax - GUI.skin.horizontalScrollbar.fixedHeight);
        }
    }

    /// <summary>
    /// 크기(size, 한 줄 높이)에 맞춘 IMGUI 스킨과 단색 텍스처 묶음. 크기가 바뀔 때만 다시 만들고, 쓰고 나면 Dispose로 텍스처를 파괴함.
    /// OnGUI 안에서만 만들 수 있음(GUI.skin을 복사함).
    /// </summary>
    public sealed class DebugGuiSkin
    {
        public readonly GUISkin Skin;
        public readonly GUIStyle Label;
        public readonly GUIStyle DimLabel;
        public readonly GUIStyle BoldLabel;
        public readonly GUIStyle WrapLabel;
        public readonly GUIStyle Button;
        public readonly GUIStyle ActiveButton;
        public readonly GUIStyle TextField;
        public readonly GUIStyle Row;
        public readonly GUIStyle Box;
        public readonly Texture2D White;
        public readonly Texture2D BackgroundTexture;
        public readonly Texture2D RowEvenTexture;
        public readonly Texture2D RowOddTexture;
        public readonly Texture2D BarTexture;
        public readonly Texture2D ActiveTexture;
        public readonly Texture2D SelectedTexture;
        // 에디터 테마에서만 만드는 것(기본 테마에서는 null). 런타임 인스펙터가 씀.
        public readonly GUIStyle Popup;
        public readonly GUIStyle Header;
        public readonly GUIStyle Tab;
        public readonly GUIStyle Checkbox;
        public readonly Texture2D LineTexture;
        public readonly Texture2D ArrowDown;
        public readonly Texture2D ArrowRight;
        public readonly bool EditorTheme;
        public readonly float Size;
        public readonly int FontSize;

        /// <summary>
        /// 한 줄 높이 size에 맞춘 스킨을 만듦. editorTheme이면 Unity 에디터 인스펙터처럼 회색 바탕, 테두리 있는 입력 칸·버튼, 체크박스를 씀.
        /// </summary>
        public DebugGuiSkin(float size, bool editorTheme = false)
        {
            Size = size;
            EditorTheme = editorTheme;
            FontSize = Mathf.Max(8, Mathf.RoundToInt(size * (editorTheme ? 0.48f : 0.5f)));
            Color text = editorTheme ? DebugGui.EditorText : DebugGui.Text;
            Color dimText = editorTheme ? DebugGui.EditorDimText : DebugGui.DimText;

            White = DebugGui.CreateTexture(Color.white);
            BackgroundTexture = DebugGui.CreateTexture(editorTheme ? DebugGui.EditorBackground : DebugGui.Background);
            RowEvenTexture = DebugGui.CreateTexture(editorTheme ? DebugGui.EditorBackground : DebugGui.RowEven);
            RowOddTexture = DebugGui.CreateTexture(editorTheme ? DebugGui.EditorField : DebugGui.RowOdd);
            BarTexture = DebugGui.CreateTexture(editorTheme ? DebugGui.EditorHeader : DebugGui.Bar);
            ActiveTexture = DebugGui.CreateTexture(editorTheme ? DebugGui.EditorActive : DebugGui.Active);
            SelectedTexture = DebugGui.CreateTexture(editorTheme ? DebugGui.EditorSelected : DebugGui.Selected);

            Skin = Object.Instantiate(GUI.skin);
            Skin.hideFlags = HideFlags.HideAndDontSave;
            int padding = Mathf.RoundToInt(size * 0.2f);

            Label = MakeStyle(Skin.label, text, null);
            Label.alignment = TextAnchor.MiddleLeft;
            Label.clipping = TextClipping.Clip;
            Label.wordWrap = false;
            Label.padding = new RectOffset(padding, padding, 0, 0);
            Label.margin = new RectOffset(0, 0, 0, 0);
            Label.richText = false;
            Skin.label = Label;

            DimLabel = new GUIStyle(Label) { normal = { textColor = dimText } };
            BoldLabel = new GUIStyle(Label) { fontStyle = FontStyle.Bold };
            WrapLabel = new GUIStyle(Label)
            {
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(padding, padding, padding, padding)
            };

            Button = MakeStyle(Skin.button, text, BarTexture);
            Button.hover.background = ActiveTexture;
            Button.active.background = SelectedTexture;
            Button.alignment = TextAnchor.MiddleCenter;
            Button.padding = new RectOffset(padding, padding, 0, 0);
            Button.margin = new RectOffset(1, 1, 1, 1);
            Button.border = new RectOffset(0, 0, 0, 0);
            Skin.button = Button;

            ActiveButton = new GUIStyle(Button) { normal = { background = ActiveTexture, textColor = Color.white } };

            TextField = MakeStyle(Skin.textField, Color.white, RowOddTexture);
            TextField.focused.background = SelectedTexture;
            TextField.focused.textColor = Color.white;
            TextField.hover.background = RowOddTexture;
            TextField.alignment = TextAnchor.MiddleLeft;
            TextField.padding = new RectOffset(padding, padding, 0, 0);
            TextField.border = new RectOffset(0, 0, 0, 0);
            TextField.clipping = TextClipping.Clip;
            Skin.textField = TextField;
            Skin.textArea = new GUIStyle(TextField) { wordWrap = true, alignment = TextAnchor.UpperLeft };

            Skin.toggle.fontSize = FontSize;
            Skin.toggle.normal.textColor = text;
            Skin.toggle.onNormal.textColor = text;

            Row = new GUIStyle(Label) { normal = { background = RowEvenTexture } };
            Box = new GUIStyle { normal = { background = BackgroundTexture } };
            Skin.box = new GUIStyle(Box);
            Skin.window = new GUIStyle
            {
                normal = { background = BarTexture, textColor = text },
                onNormal = { background = BarTexture, textColor = text },
                padding = new RectOffset(padding, padding, padding, padding),
                border = new RectOffset(0, 0, 0, 0)
            };

            // 터치로도 잡을 수 있게 스크롤바를 줄 높이만큼 굵게 함.
            float bar = Mathf.Max(12f, size * 0.75f);
            Skin.verticalScrollbar = MakeBar(Skin.verticalScrollbar, BarTexture);
            Skin.verticalScrollbar.fixedWidth = bar;
            Skin.verticalScrollbarThumb = MakeBar(Skin.verticalScrollbarThumb, ActiveTexture);
            Skin.verticalScrollbarThumb.fixedWidth = bar;
            Skin.verticalScrollbarThumb.fixedHeight = 0f;
            Skin.horizontalScrollbar = MakeBar(Skin.horizontalScrollbar, BarTexture);
            Skin.horizontalScrollbar.fixedHeight = bar;
            Skin.horizontalScrollbarThumb = MakeBar(Skin.horizontalScrollbarThumb, ActiveTexture);
            Skin.horizontalScrollbarThumb.fixedHeight = bar;
            Skin.horizontalScrollbarThumb.fixedWidth = 0f;
            Skin.verticalScrollbarUpButton = new GUIStyle { fixedWidth = 0f, fixedHeight = 0f };
            Skin.verticalScrollbarDownButton = new GUIStyle { fixedWidth = 0f, fixedHeight = 0f };
            Skin.horizontalScrollbarLeftButton = new GUIStyle { fixedWidth = 0f, fixedHeight = 0f };
            Skin.horizontalScrollbarRightButton = new GUIStyle { fixedWidth = 0f, fixedHeight = 0f };

            Skin.horizontalSlider = MakeBar(Skin.horizontalSlider, BarTexture);
            Skin.horizontalSlider.fixedHeight = Mathf.Max(6f, size * 0.3f);
            Skin.horizontalSlider.margin = new RectOffset(0, 0, Mathf.RoundToInt(size * 0.35f), 0);
            Skin.horizontalSliderThumb = MakeBar(Skin.horizontalSliderThumb, ActiveTexture);
            Skin.horizontalSliderThumb.fixedWidth = Mathf.Max(8f, size * 0.5f);
            Skin.horizontalSliderThumb.fixedHeight = Mathf.Max(6f, size * 0.3f);

            if (editorTheme) ApplyEditorTheme(size, padding, ref Popup, ref Header, ref Tab, ref Checkbox, ref LineTexture, ref ArrowDown, ref ArrowRight);
        }

        // 에디터 테마에서 만든 텍스처. Dispose에서 함께 파괴함.
        private readonly List<Texture2D> _extraTextures = new List<Texture2D>();

        private Texture2D Keep(Texture2D texture)
        {
            _extraTextures.Add(texture);
            return texture;
        }

        /// <summary>
        /// 에디터 인스펙터처럼 보이게 입력 칸·버튼에 1픽셀 테두리를 두르고, 고르는 칸(Popup)·컴포넌트 머리(Header)·창 탭(Tab)·체크박스·화살표를 만듦.
        /// 테두리는 3×3 텍스처를 GUIStyle.border 1로 늘려 그림.
        /// </summary>
        private void ApplyEditorTheme(float size, int padding, ref GUIStyle popup, ref GUIStyle header, ref GUIStyle tab, ref GUIStyle checkbox,
            ref Texture2D line, ref Texture2D arrowDown, ref Texture2D arrowRight)
        {
            RectOffset one = new RectOffset(1, 1, 1, 1);
            Texture2D field = Keep(DebugGui.CreateBorderTexture(DebugGui.EditorField, DebugGui.EditorFieldBorder));
            Texture2D fieldFocus = Keep(DebugGui.CreateBorderTexture(DebugGui.EditorField, DebugGui.EditorFocusBorder));
            Texture2D button = Keep(DebugGui.CreateBorderTexture(DebugGui.EditorButton, DebugGui.EditorButtonBorder));
            Texture2D buttonHover = Keep(DebugGui.CreateBorderTexture(DebugGui.EditorButtonHover, DebugGui.EditorButtonBorder));
            Texture2D buttonDown = Keep(DebugGui.CreateBorderTexture(DebugGui.EditorActive, DebugGui.EditorButtonBorder));
            int margin = Mathf.Max(1, Mathf.RoundToInt(size * 0.07f));

            TextField.normal.background = field;
            TextField.hover.background = field;
            TextField.active.background = fieldFocus;
            TextField.focused.background = fieldFocus;
            TextField.focused.textColor = DebugGui.EditorText;
            TextField.normal.textColor = DebugGui.EditorText;
            TextField.hover.textColor = DebugGui.EditorText;
            TextField.border = one;
            TextField.margin = new RectOffset(margin, margin, margin, margin);

            Button.normal.background = button;
            Button.hover.background = buttonHover;
            Button.active.background = buttonDown;
            Button.focused.background = button;
            Button.border = one;
            Button.margin = new RectOffset(margin, margin, margin, margin);
            ActiveButton.normal.background = buttonDown;
            ActiveButton.border = one;
            ActiveButton.margin = Button.margin;

            // 에디터의 고르는 칸: 입력 칸 바탕에 글자는 왼쪽, 오른쪽에 ▼ 자리를 비워 둠(화살표는 쓰는 쪽이 그림).
            popup = new GUIStyle(Button)
            {
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(padding, Mathf.RoundToInt(size * 0.7f), 0, 0),
                clipping = TextClipping.Clip
            };
            popup.normal.background = button;
            popup.hover.background = buttonHover;

            header = new GUIStyle(Label) { fontStyle = FontStyle.Bold };
            header.normal.background = Keep(DebugGui.CreateTexture(DebugGui.EditorHeader));
            tab = new GUIStyle(Label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            tab.normal.background = Keep(DebugGui.CreateTexture(DebugGui.EditorTab));

            checkbox = new GUIStyle
            {
                normal = { background = Keep(DebugGui.CreateCheckboxTexture(DebugGui.EditorField, DebugGui.EditorFieldBorder, DebugGui.EditorCheck, false)) },
                onNormal = { background = Keep(DebugGui.CreateCheckboxTexture(DebugGui.EditorField, DebugGui.EditorFieldBorder, DebugGui.EditorCheck, true)) },
                hover = { background = Keep(DebugGui.CreateCheckboxTexture(DebugGui.EditorField, DebugGui.EditorFocusBorder, DebugGui.EditorCheck, false)) },
                onHover = { background = Keep(DebugGui.CreateCheckboxTexture(DebugGui.EditorField, DebugGui.EditorFocusBorder, DebugGui.EditorCheck, true)) }
            };
            checkbox.active.background = checkbox.hover.background;
            checkbox.onActive.background = checkbox.onHover.background;

            line = Keep(DebugGui.CreateTexture(DebugGui.EditorLine));
            arrowDown = Keep(DebugGui.CreateArrowTexture(true));
            arrowRight = Keep(DebugGui.CreateArrowTexture(false));

            Skin.verticalScrollbar.normal.background = Keep(DebugGui.CreateTexture(DebugGui.EditorBackground));
            Texture2D thumb = Keep(DebugGui.CreateTexture(new Color(0.37f, 0.37f, 0.37f, 1f)));
            Skin.verticalScrollbarThumb.normal.background = thumb;
            Skin.verticalScrollbarThumb.hover.background = thumb;
            Skin.verticalScrollbarThumb.active.background = thumb;
            Skin.horizontalScrollbar.normal.background = Skin.verticalScrollbar.normal.background;
            Skin.horizontalScrollbarThumb.normal.background = thumb;
            Skin.horizontalScrollbarThumb.hover.background = thumb;
            Skin.horizontalScrollbarThumb.active.background = thumb;
        }

        /// <summary>체크박스를 rect 가운데에 줄 높이의 0.6 크기로 그림. 눌렀으면 바뀐 값을 돌려줌. 에디터 테마가 아니면 기본 토글.</summary>
        public bool DrawCheckbox(Rect rect, bool value)
        {
            if (Checkbox == null) return GUI.Toggle(rect, value, GUIContent.none);

            float box = Mathf.Round(Size * 0.6f);
            Rect boxRect = new Rect(rect.x + Mathf.Round((rect.width - box) * 0.5f), rect.y + Mathf.Round((rect.height - box) * 0.5f), box, box);
            return GUI.Toggle(boxRect, value, GUIContent.none, Checkbox);
        }

        /// <summary>펼치기·접기 버튼. 에디터 테마면 삼각형 그림을, 아니면 ▼·► 글자를 씀. 눌렸으면 true.</summary>
        public bool FoldoutButton(Rect rect, bool open)
        {
            if (!ArrowDown) return GUI.Button(rect, open ? "\u25BC" : "\u25BA", Label);

            bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
            DrawArrow(rect, open, DebugGui.EditorDimText);
            return clicked;
        }

        /// <summary>펼치기 화살표를 rect 가운데에 그림(Repaint 때만).</summary>
        public void DrawArrow(Rect rect, bool open, Color tint)
        {
            Texture2D texture = open ? ArrowDown : ArrowRight;
            if (!texture || Event.current.type != EventType.Repaint) return;

            float arrow = Mathf.Round(Size * 0.55f);
            Color previous = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(new Rect(rect.x + (rect.width - arrow) * 0.5f, rect.y + (rect.height - arrow) * 0.5f, arrow, arrow), texture);
            GUI.color = previous;
        }

        /// <summary>만든 텍스처와 스킨을 파괴함.</summary>
        public void Dispose()
        {
            Destroy(White);
            Destroy(BackgroundTexture);
            Destroy(RowEvenTexture);
            Destroy(RowOddTexture);
            Destroy(BarTexture);
            Destroy(ActiveTexture);
            Destroy(SelectedTexture);
            for (int i = 0; i < _extraTextures.Count; i++) Destroy(_extraTextures[i]);
            _extraTextures.Clear();
            Destroy(Skin);
        }

        /// <summary>색 칠한 사각형을 그림(Repaint 때만).</summary>
        public void Fill(Rect rect, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;

            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, White);
            GUI.color = previous;
        }

        private GUIStyle MakeStyle(GUIStyle source, Color textColor, Texture2D background)
        {
            GUIStyle style = new GUIStyle(source) { fontSize = FontSize };
            SetState(style.normal, textColor, background);
            SetState(style.hover, textColor, background);
            SetState(style.active, textColor, background);
            SetState(style.focused, textColor, background);
            SetState(style.onNormal, textColor, background);
            SetState(style.onHover, textColor, background);
            SetState(style.onActive, textColor, background);
            SetState(style.onFocused, textColor, background);
            return style;
        }

        private static GUIStyle MakeBar(GUIStyle source, Texture2D background)
        {
            GUIStyle style = new GUIStyle(source)
            {
                border = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                overflow = new RectOffset(0, 0, 0, 0)
            };
            style.normal.background = background;
            style.hover.background = background;
            style.active.background = background;
            style.focused.background = background;
#if UNITY_EDITOR
            // scaledBackgrounds는 Editor에만 있는 API(고해상도 화면용 배경). Player에는 없어 감싸지 않으면 빌드가 실패함.
            style.normal.scaledBackgrounds = null;
            style.hover.scaledBackgrounds = null;
            style.active.scaledBackgrounds = null;
            style.focused.scaledBackgrounds = null;
#endif
            return style;
        }

        private static void SetState(GUIStyleState state, Color textColor, Texture2D background)
        {
            state.textColor = textColor;
            state.background = background;
#if UNITY_EDITOR
            state.scaledBackgrounds = null;
#endif
        }

        private static void Destroy(Object target)
        {
            if (target) Object.Destroy(target);
        }
    }
}
