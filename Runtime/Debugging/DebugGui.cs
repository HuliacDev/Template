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

        public static readonly Color Background = new Color(0.11f, 0.11f, 0.12f, 0.96f);
        public static readonly Color RowEven = new Color(0.15f, 0.15f, 0.16f, 1f);
        public static readonly Color RowOdd = new Color(0.19f, 0.19f, 0.2f, 1f);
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
        public readonly GUIStyle SmallLabel;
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
        public readonly float Size;
        public readonly int FontSize;

        public DebugGuiSkin(float size)
        {
            Size = size;
            FontSize = Mathf.Max(8, Mathf.RoundToInt(size * 0.5f));

            White = DebugGui.CreateTexture(Color.white);
            BackgroundTexture = DebugGui.CreateTexture(DebugGui.Background);
            RowEvenTexture = DebugGui.CreateTexture(DebugGui.RowEven);
            RowOddTexture = DebugGui.CreateTexture(DebugGui.RowOdd);
            BarTexture = DebugGui.CreateTexture(DebugGui.Bar);
            ActiveTexture = DebugGui.CreateTexture(DebugGui.Active);
            SelectedTexture = DebugGui.CreateTexture(DebugGui.Selected);

            Skin = Object.Instantiate(GUI.skin);
            Skin.hideFlags = HideFlags.HideAndDontSave;
            int padding = Mathf.RoundToInt(size * 0.2f);

            Label = MakeStyle(Skin.label, DebugGui.Text, null);
            Label.alignment = TextAnchor.MiddleLeft;
            Label.clipping = TextClipping.Clip;
            Label.wordWrap = false;
            Label.padding = new RectOffset(padding, padding, 0, 0);
            Label.margin = new RectOffset(0, 0, 0, 0);
            Label.richText = false;
            Skin.label = Label;

            DimLabel = new GUIStyle(Label) { normal = { textColor = DebugGui.DimText } };
            BoldLabel = new GUIStyle(Label) { fontStyle = FontStyle.Bold };
            SmallLabel = new GUIStyle(Label)
            {
                fontSize = Mathf.Max(8, Mathf.RoundToInt(FontSize * 0.85f)),
                alignment = TextAnchor.LowerLeft,
                padding = new RectOffset(2, 2, 1, 1)
            };
            WrapLabel = new GUIStyle(Label)
            {
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(padding, padding, padding, padding)
            };

            Button = MakeStyle(Skin.button, DebugGui.Text, BarTexture);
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
            Skin.toggle.normal.textColor = DebugGui.Text;
            Skin.toggle.onNormal.textColor = DebugGui.Text;

            Row = new GUIStyle(Label) { normal = { background = RowEvenTexture } };
            Box = new GUIStyle { normal = { background = BackgroundTexture } };
            Skin.box = new GUIStyle(Box);
            Skin.window = new GUIStyle
            {
                normal = { background = BarTexture, textColor = DebugGui.Text },
                onNormal = { background = BarTexture, textColor = DebugGui.Text },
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
            style.normal.scaledBackgrounds = null;
            style.hover.scaledBackgrounds = null;
            style.active.scaledBackgrounds = null;
            style.focused.scaledBackgrounds = null;
            return style;
        }

        private static void SetState(GUIStyleState state, Color textColor, Texture2D background)
        {
            state.textColor = textColor;
            state.background = background;
            state.scaledBackgrounds = null;
        }

        private static void Destroy(Object target)
        {
            if (target) Object.Destroy(target);
        }
    }
}
