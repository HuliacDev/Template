using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace HuliacDev.UI
{
    /// <summary>
    /// 옵션 패널의 uGUI 요소를 코드로 만드는 도우미.
    /// 프리팹 없이 SystemCanvas 아래에 만들기 위해 레거시 Text와 Image만 쓰며, 글꼴은 엔진에 들어 있는 LegacyRuntime.ttf를 씀
    /// (TextMeshPro 기본 글꼴은 프로젝트마다 없을 수 있음). 크기는 SystemCanvas의 CanvasScaler 기준 해상도(1920x1080) 단위임.
    /// </summary>
    internal static class OptionsUi
    {
        /// <summary>엔진 기본 글꼴 이름. 2022.2부터 Arial.ttf 대신 이 이름을 씀.</summary>
        private const string BuiltinFontName = "LegacyRuntime.ttf";

        /// <summary>항목 한 줄의 높이.</summary>
        public const float RowHeight = 56f;

        /// <summary>항목 오른쪽 조작 영역의 너비.</summary>
        public const float ControlWidth = 380f;

        /// <summary>항목 이름 글자 크기.</summary>
        public const int LabelFontSize = 24;

        /// <summary>빈 값을 나타내는 글자.</summary>
        public const string EmptyText = "(empty)";

        /// <summary>탭 줄 아래 가로 스크롤바 자리의 높이(바와 위 여백).</summary>
        private const float TabStripScrollbarHeight = 8f;

        /// <summary>글자 입력 칸의 글자 크기.</summary>
        private const int TextFieldFontSize = 22;

        /// <summary>글자 입력 칸 안쪽 여백.</summary>
        private const float TextFieldInset = 8f;

        public static readonly Color DimColor = new Color(0f, 0f, 0f, 0.6f);
        public static readonly Color WindowColor = new Color(0.12f, 0.12f, 0.14f, 1f);
        public static readonly Color ViewportColor = new Color(0.09f, 0.09f, 0.1f, 1f);
        public static readonly Color ButtonColor = new Color(0.26f, 0.27f, 0.31f, 1f);
        public static readonly Color FieldColor = new Color(0.16f, 0.17f, 0.2f, 1f);
        public static readonly Color ActiveTabColor = new Color(0.2f, 0.45f, 0.85f, 1f);
        public static readonly Color AccentColor = new Color(0.36f, 0.76f, 0.36f, 1f);
        public static readonly Color TextColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        public static readonly Color MutedTextColor = new Color(0.7f, 0.7f, 0.72f, 1f);

        private static Font s_font;
        private static Sprite s_eyeSprite;
        private static Sprite s_slashedEyeSprite;

        /// <summary>
        /// 엔진 기본 글꼴을 돌려줌. 처음 한 번만 불러오고 이후에는 같은 객체를 씀.
        /// </summary>
        public static Font GetFont()
        {
            if (!s_font)
            {
                s_font = Resources.GetBuiltinResource<Font>(BuiltinFontName);
            }

            return s_font;
        }

        /// <summary>
        /// 부모 아래에 RectTransform을 가진 빈 오브젝트를 만듦.
        /// </summary>
        public static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            RectTransform rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        /// <summary>
        /// RectTransform을 부모 전체에 맞춤. inset만큼 네 변을 안쪽으로 들임.
        /// </summary>
        public static void Stretch(RectTransform rect, float inset = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }

        /// <summary>
        /// 색만 칠한 Image를 붙임. 입력을 받아야 하는 배경만 raycastTarget을 켬.
        /// </summary>
        public static Image AddImage(RectTransform rect, Color color, bool raycastTarget)
        {
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycastTarget;
            return image;
        }

        /// <summary>
        /// 글자를 그리는 레거시 Text를 붙임. 입력을 받지 않으므로 raycastTarget을 끔.
        /// </summary>
        public static Text AddText(RectTransform rect, string content, int fontSize, TextAnchor alignment, Color color)
        {
            Text text = rect.gameObject.AddComponent<Text>();
            text.font = GetFont();
            text.text = content;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = color;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        /// <summary>
        /// 레이아웃 그룹이 쓸 크기를 정함. 0 이하인 값은 지정하지 않음(-1).
        /// </summary>
        public static LayoutElement AddLayout(RectTransform rect, float preferredWidth, float preferredHeight, float flexibleWidth = -1f, float flexibleHeight = -1f)
        {
            LayoutElement layout = rect.gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = preferredWidth > 0f ? preferredWidth : -1f;
            layout.minWidth = preferredWidth > 0f ? preferredWidth : -1f;
            layout.preferredHeight = preferredHeight > 0f ? preferredHeight : -1f;
            layout.minHeight = preferredHeight > 0f ? preferredHeight : -1f;
            layout.flexibleWidth = flexibleWidth;
            layout.flexibleHeight = flexibleHeight;
            return layout;
        }

        /// <summary>
        /// 자식을 세로로 쌓는 레이아웃 그룹을 붙임. 자식 너비는 부모에 맞추고 높이는 자식이 원하는 만큼 씀.
        /// </summary>
        public static VerticalLayoutGroup AddVerticalLayout(RectTransform rect, int padding, float spacing)
        {
            VerticalLayoutGroup layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return layout;
        }

        /// <summary>
        /// 자식을 가로로 늘어놓는 레이아웃 그룹을 붙임. 자식 크기는 각자의 LayoutElement를 따름.
        /// </summary>
        public static HorizontalLayoutGroup AddHorizontalLayout(RectTransform rect, float spacing, TextAnchor alignment)
        {
            HorizontalLayoutGroup layout = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = alignment;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            return layout;
        }

        /// <summary>
        /// 배경 Image와 가운데 글자를 가진 버튼을 만듦. 누르면 onClick을 부름.
        /// </summary>
        public static Button CreateButton(string name, Transform parent, string label, int fontSize, UnityAction onClick)
        {
            RectTransform rect = CreateRect(name, parent);
            Image background = AddImage(rect, ButtonColor, true);

            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            button.onClick.AddListener(onClick);

            RectTransform labelRect = CreateRect("Text", rect);
            Stretch(labelRect, 4f);
            AddText(labelRect, label, fontSize, TextAnchor.MiddleCenter, TextColor);
            return button;
        }

        /// <summary>
        /// 왼쪽에 항목 이름, 오른쪽에 조작 영역을 둔 한 줄을 만들고 조작 영역을 돌려줌.
        /// </summary>
        public static RectTransform CreateRow(Transform parent, string label, out GameObject row)
        {
            RectTransform rowRect = CreateRect("Row", parent);
            AddLayout(rowRect, 0f, RowHeight);
            AddHorizontalLayout(rowRect, 12f, TextAnchor.MiddleLeft);
            row = rowRect.gameObject;

            RectTransform labelRect = CreateRect("Label", rowRect);
            AddLayout(labelRect, 0f, RowHeight, 1f);
            AddText(labelRect, label, LabelFontSize, TextAnchor.MiddleLeft, TextColor);

            RectTransform control = CreateRect("Control", rowRect);
            AddLayout(control, ControlWidth, RowHeight);
            AddHorizontalLayout(control, 8f, TextAnchor.MiddleLeft);
            return control;
        }

        /// <summary>
        /// 체크 상자 모양의 Toggle을 만듦.
        /// </summary>
        public static Toggle CreateToggle(Transform parent)
        {
            RectTransform box = CreateRect("Toggle", parent);
            AddLayout(box, 44f, 44f);
            Image background = AddImage(box, ButtonColor, true);

            RectTransform checkRect = CreateRect("Checkmark", box);
            Stretch(checkRect, 9f);
            Image checkmark = AddImage(checkRect, AccentColor, false);

            Toggle toggle = box.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = background;
            toggle.graphic = checkmark;
            toggle.toggleTransition = Toggle.ToggleTransition.None;
            return toggle;
        }

        /// <summary>
        /// 가로 Slider를 만듦. 막대·채움·손잡이는 단색 Image로 그림.
        /// </summary>
        public static Slider CreateSlider(Transform parent, float width)
        {
            RectTransform root = CreateRect("Slider", parent);
            AddLayout(root, width, 36f);

            RectTransform background = CreateRect("Background", root);
            background.anchorMin = new Vector2(0f, 0.35f);
            background.anchorMax = new Vector2(1f, 0.65f);
            background.offsetMin = Vector2.zero;
            background.offsetMax = Vector2.zero;
            // 트랙을 눌러 값을 옮기고 손잡이 밖에서 시작한 끌기도 받도록 배경이 입력을 받음(Unity 기본 슬라이더와 같음).
            AddImage(background, ButtonColor, true);

            RectTransform fillArea = CreateRect("Fill Area", root);
            fillArea.anchorMin = new Vector2(0f, 0.35f);
            fillArea.anchorMax = new Vector2(1f, 0.65f);
            fillArea.offsetMin = new Vector2(5f, 0f);
            fillArea.offsetMax = new Vector2(-15f, 0f);

            RectTransform fill = CreateRect("Fill", fillArea);
            fill.sizeDelta = new Vector2(10f, 0f);
            AddImage(fill, ActiveTabColor, false);

            RectTransform handleArea = CreateRect("Handle Slide Area", root);
            Stretch(handleArea);
            handleArea.offsetMin = new Vector2(10f, 0f);
            handleArea.offsetMax = new Vector2(-10f, 0f);

            RectTransform handle = CreateRect("Handle", handleArea);
            handle.sizeDelta = new Vector2(20f, 0f);
            Image handleImage = AddImage(handle, TextColor, true);

            Slider slider = root.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImage;
            slider.direction = Slider.Direction.LeftToRight;
            return slider;
        }

        /// <summary>
        /// 눌러서 숫자를 직접 적는 입력 칸을 만듦. isInteger면 정수만, 아니면 소수까지 받음.
        /// </summary>
        public static InputField CreateNumberField(Transform parent, float width, bool isInteger)
        {
            RectTransform rect = CreateRect("Value", parent);
            AddLayout(rect, width, 44f);
            // 눌러서 입력을 시작해야 하므로 배경이 입력을 받음. 입력 칸임을 알 수 있게 줄 배경보다 밝은 색으로 보임.
            Image background = AddImage(rect, FieldColor, true);

            RectTransform textRect = CreateRect("Text", rect);
            Stretch(textRect, 4f);
            Text text = AddText(textRect, string.Empty, LabelFontSize, TextAnchor.MiddleCenter, TextColor);
            // InputField는 한 줄 글자가 칸을 넘칠 때 스스로 잘라 보이므로 줄바꿈을 끔.
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.supportRichText = false;

            InputField field = rect.gameObject.AddComponent<InputField>();
            field.targetGraphic = background;
            field.textComponent = text;
            field.lineType = InputField.LineType.SingleLine;
            field.contentType = isInteger ? InputField.ContentType.IntegerNumber : InputField.ContentType.DecimalNumber;
            field.characterLimit = 12;
            return field;
        }

        /// <summary>
        /// 글자를 적는 입력 칸을 만듦. 남은 너비를 모두 쓰며, isMultiLine이면 Enter로 줄을 바꾸는 여러 줄 칸임.
        /// 비어 있으면 흐린 (empty)를 보이고, 어두운 칸에서도 보이도록 커서를 밝은 색으로 그림.
        /// </summary>
        public static InputField CreateTextField(Transform parent, float height, bool isMultiLine)
        {
            RectTransform rect = CreateRect("Input", parent);
            AddLayout(rect, 0f, height, 1f);
            Image background = AddImage(rect, FieldColor, true);
            TextAnchor alignment = isMultiLine ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;

            RectTransform textRect = CreateRect("Text", rect);
            Stretch(textRect, TextFieldInset);
            Text text = AddText(textRect, string.Empty, TextFieldFontSize, alignment, TextColor);
            // 한 줄 칸은 InputField가 넘치는 글자를 스스로 잘라 보이므로 줄바꿈을 끔.
            text.horizontalOverflow = isMultiLine ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            text.supportRichText = false;

            RectTransform placeholderRect = CreateRect("Placeholder", rect);
            Stretch(placeholderRect, TextFieldInset);
            Text placeholder = AddText(placeholderRect, EmptyText, TextFieldFontSize, alignment, MutedTextColor);
            placeholder.fontStyle = FontStyle.Italic;

            InputField field = rect.gameObject.AddComponent<InputField>();
            field.targetGraphic = background;
            field.textComponent = text;
            field.placeholder = placeholder;
            // contentType을 정하면 줄 방식이 바뀔 수 있어 먼저 정함.
            field.contentType = InputField.ContentType.Standard;
            field.lineType = isMultiLine ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
            field.characterLimit = 0;
            field.customCaretColor = true;
            field.caretColor = TextColor;
            return field;
        }

        /// <summary>
        /// 눈 모양 아이콘을 돌려줌. isSlashed면 사선을 그은 눈(누르면 다시 가림), 아니면 뜬 눈(누르면 보임).
        /// 흰색으로 그리므로 Image.color로 색을 정함. 처음 한 번만 만들고 이후에는 같은 객체를 씀.
        /// </summary>
        public static Sprite GetEyeSprite(bool isSlashed)
        {
            if (isSlashed)
            {
                if (!s_slashedEyeSprite) s_slashedEyeSprite = CreateEyeSprite(true);
                return s_slashedEyeSprite;
            }

            if (!s_eyeSprite) s_eyeSprite = CreateEyeSprite(false);
            return s_eyeSprite;
        }

        /// <summary>
        /// 눈 모양(타원 테두리와 눈동자, 필요하면 사선)을 거리 기준으로 가장자리를 부드럽게 그린 텍스처로 스프라이트를 만듦.
        /// </summary>
        private static Sprite CreateEyeSprite(bool isSlashed)
        {
            const int size = 64;
            const float halfWidth = 28f;
            const float halfHeight = 17f;
            const float stroke = 4.5f;
            const float pupilRadius = 8f;
            const float slashHalfThickness = 2.5f;

            Color32[] pixels = new Color32[size * size];
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x - center;
                    float py = y - center;

                    // 타원까지의 대략적인 거리(바깥 양수). 테두리는 그 절댓값이 두께의 절반 안인 곳임.
                    float ellipse = (Mathf.Sqrt(px * px / (halfWidth * halfWidth) + py * py / (halfHeight * halfHeight)) - 1f) * halfHeight;
                    float coverage = Mathf.Clamp01(stroke * 0.5f + 0.5f - Mathf.Abs(ellipse));

                    float pupil = Mathf.Sqrt(px * px + py * py) - pupilRadius;
                    coverage = Mathf.Max(coverage, Mathf.Clamp01(0.5f - pupil));

                    if (isSlashed)
                    {
                        // 왼쪽 아래에서 오른쪽 위로 긋는 선분까지의 거리
                        float along = Mathf.Clamp((px + py) * 0.5f, -halfWidth * 0.8f, halfWidth * 0.8f);
                        float dx = px - along;
                        float dy = py - along;
                        float slash = Mathf.Sqrt(dx * dx + dy * dy) - slashHalfThickness;
                        coverage = Mathf.Max(coverage, Mathf.Clamp01(0.5f - slash));
                    }

                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }

            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = isSlashed ? "OptionsEyeSlashed" : "OptionsEye",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        /// <summary>
        /// 조작 영역 안에 값을 보여 주는 글자를 만듦.
        /// </summary>
        public static Text CreateValueText(Transform parent, float width)
        {
            RectTransform rect = CreateRect("Value", parent);
            AddLayout(rect, width, 44f);
            return AddText(rect, string.Empty, LabelFontSize, TextAnchor.MiddleCenter, TextColor);
        }

        /// <summary>
        /// 탭 버튼을 가로로 늘어놓는 줄을 만들고 버튼을 넣을 Content를 돌려줌. root는 줄 전체를 켜고 끌 때 쓰는 오브젝트임.
        /// 버튼이 줄 너비를 넘으면 창 밖으로 나가지 않고 잘려 보이며, 줄을 좌우로 끌거나 마우스 휠을 굴려 넘김.
        /// 넘칠 때만 줄 아래에 얇은 가로 스크롤바가 보여 넘길 수 있음을 알림(바를 끌어도 넘어감).
        /// </summary>
        public static RectTransform CreateTabStrip(string name, Transform parent, float height, out GameObject root, out ScrollRect scrollRect)
        {
            RectTransform rootRect = CreateRect(name, parent);
            AddLayout(rootRect, 0f, height + TabStripScrollbarHeight);
            root = rootRect.gameObject;

            RectTransform viewport = CreateRect("Viewport", rootRect);
            Stretch(viewport);
            viewport.offsetMin = new Vector2(0f, TabStripScrollbarHeight);
            // 버튼 사이 틈과 빈 곳에서도 끌기·휠이 줄로 가도록 창과 같은 색 배경이 입력을 받음(없으면 뒤의 어두운 배경이 받아 넘기지 못함).
            AddImage(viewport, WindowColor, true);
            viewport.gameObject.AddComponent<RectMask2D>();

            RectTransform content = CreateRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 0f);
            content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 0.5f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            AddHorizontalLayout(content, 8f, TextAnchor.MiddleLeft);
            ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            RectTransform bar = CreateRect("Scrollbar", rootRect);
            bar.anchorMin = new Vector2(0f, 0f);
            bar.anchorMax = new Vector2(1f, 0f);
            bar.pivot = new Vector2(0.5f, 0f);
            bar.sizeDelta = new Vector2(0f, TabStripScrollbarHeight - 2f);
            AddImage(bar, ViewportColor, true);

            RectTransform slidingArea = CreateRect("Sliding Area", bar);
            Stretch(slidingArea);

            RectTransform handle = CreateRect("Handle", slidingArea);
            handle.sizeDelta = Vector2.zero;
            Image handleImage = AddImage(handle, MutedTextColor, true);

            Scrollbar scrollbar = bar.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handleImage;
            scrollbar.direction = Scrollbar.Direction.LeftToRight;

            // 끌기와 휠은 버튼이 받지 않아 줄까지 올라오므로 버튼 위에서도 넘길 수 있음.
            scrollRect = root.AddComponent<TabStripScrollRect>();
            scrollRect.content = content;
            scrollRect.viewport = viewport;
            scrollRect.horizontal = true;
            scrollRect.vertical = false;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 40f;
            scrollRect.horizontalScrollbar = scrollbar;
            // 넘치지 않으면 바를 숨김. 바 자리는 그대로 비워 두어 탭이 늘거나 줄어도 아래 내용이 위아래로 움직이지 않게 함.
            scrollRect.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return content;
        }

        /// <summary>
        /// 세로로 스크롤하는 영역을 만들고 내용을 넣을 Content를 돌려줌. 내용이 넘치면 오른쪽에 스크롤바가 보임.
        /// </summary>
        public static RectTransform CreateScrollView(Transform parent, out ScrollRect scrollRect)
        {
            RectTransform root = CreateRect("Scroll View", parent);
            AddLayout(root, 0f, 0f, 1f, 1f);

            RectTransform viewport = CreateRect("Viewport", root);
            Stretch(viewport);
            // 스크롤바가 보이면 ScrollRect가 Viewport 너비만 줄임. 왼쪽 위 기준이어야 왼쪽은 그대로 두고 오른쪽만 줄어듦.
            viewport.pivot = new Vector2(0f, 1f);
            // 빈 곳을 끌어도 스크롤되도록 Viewport가 입력을 받음. 보이는 배경색이라 투명 Image로 클릭을 막는 경우가 아님.
            AddImage(viewport, ViewportColor, true);
            viewport.gameObject.AddComponent<RectMask2D>();

            RectTransform content = CreateRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            AddVerticalLayout(content, 16, 8f);
            ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            RectTransform bar = CreateRect("Scrollbar", root);
            bar.anchorMin = new Vector2(1f, 0f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(1f, 0.5f);
            bar.sizeDelta = new Vector2(16f, 0f);
            AddImage(bar, ButtonColor, true);

            RectTransform slidingArea = CreateRect("Sliding Area", bar);
            Stretch(slidingArea, 2f);

            RectTransform handle = CreateRect("Handle", slidingArea);
            handle.sizeDelta = Vector2.zero;
            Image handleImage = AddImage(handle, MutedTextColor, true);

            Scrollbar scrollbar = bar.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handleImage;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;

            scrollRect = root.gameObject.AddComponent<ScrollRect>();
            scrollRect.content = content;
            scrollRect.viewport = viewport;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 40f;
            scrollRect.verticalScrollbar = scrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            scrollRect.verticalScrollbarSpacing = 4f;
            return content;
        }
    }
}
