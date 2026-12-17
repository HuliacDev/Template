using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using ZLogger;

namespace HuliacDev.UI
{
    /// <summary>
    /// 옵션 패널의 탭(또는 서브 탭) 하나에 항목(토글·슬라이더·증감·글자 입력·버튼·그림 미리보기)을 더하는 창구.
    /// 항목은 값을 읽는 getter와 바꾸는 setter로 프로젝트 값에 연결하며, 패널을 열거나 탭을 고를 때마다 getter로 화면을 다시 채움.
    /// 그 사이에 값이 바뀌면(버튼이 다른 항목의 값을 바꿈, 비동기 작업이 끝남) Refresh를 불러 다시 그림.
    /// setter는 조작할 때 바로 불리므로, 값을 적용하거나 저장하는 일은 setter가 맡음(Settings 탭의 기본 항목만 저장 버튼으로 Settings.json에 씀).
    /// <para>
    /// 항목이 많은 탭은 AddSubTab으로 서브 탭을 나눔. 서브 탭 버튼은 탭 줄 아래에 한 줄 더 생기고, 고른 서브 탭의 항목만 보임.
    /// 탭에 직접 더한 항목은 어느 서브 탭을 고르든 그 위에 늘 보임.
    /// </para>
    /// </summary>
    public sealed class OptionsTab
    {
        private const string EmptyValueText = "(empty)";
        private const float TextLabelWidth = 320f;
        private const int TextValueFontSize = 20;
        private const int TextValueMinFontSize = 12;
        private const float SubTabStripHeight = 48f;
        private const float SubTabButtonWidth = 190f;
        private const float SubTabButtonHeight = 44f;
        private const int SubTabFontSize = 22;
        private const float InputLineHeight = 30f;
        private const float InputPadding = 14f;
        private const float RevealButtonSize = 44f;
        private const float PreviewLabelHeight = 32f;
        private const float PreviewMinHeight = 60f;
        private const string NoImageText = "(no image)";
        private const string NoChoiceText = "(none)";
        private const float ChoiceButtonWidth = 56f;
        // 고르는 항목은 값 칸이 버튼 사이라 이름 칸을 넓혀도 장치 이름이 들어감. 키 경로 이름이 접히지 않게 넓힘
        private const float ChoiceLabelWidth = 440f;
        private const char SecretChar = '●';
        /// <summary>슬라이더와 소수 간격 증감 항목이 보여 주고 setter에 넘기는 소수 자릿수. 형식 문자열과 반올림이 함께 씀.</summary>
        private const int ShownDecimals = 2;
        private static readonly string SliderFormat = "0." + new string('0', ShownDecimals);
        private static readonly string StepperFormat = "0." + new string('#', ShownDecimals);

        private readonly List<OptionItem> _items = new List<OptionItem>();
        private readonly Transform _content;
        private readonly Microsoft.Extensions.Logging.ILogger _logger;
        private readonly ScrollRect _pageScrollRect;
        /// <summary>이 탭이 서브 탭이면 그 탭. 첫 항목이 생길 때 숨겨 둔 서브 탭 버튼을 보이게 하는 데 씀.</summary>
        private OptionsTab _parentTab;
        private List<SubTabEntry> _subTabs;
        private RectTransform _subTabBar;
        private RectTransform _subPages;
        private GameObject _subTabStrip;
        private int _activeSubTabIndex;
        private bool _isSelected;

        /// <summary>탭 이름.</summary>
        public string Title { get; }

        /// <summary>
        /// 이름, 항목을 넣을 부모, 항목 오류를 남길 로거로 탭을 구성함. 패널이 만들며 프로젝트는 OptionsPanel.AddTab으로 받음.
        /// pageScrollRect는 이 탭의 페이지를 담은 세로 스크롤 영역으로, 서브 탭 줄을 그 바로 위에 만들고 서브 탭을 고르면 맨 위로 올리는 데 씀.
        /// null이면 서브 탭을 만들 수 없는 탭임(Settings 탭, 서브 탭).
        /// </summary>
        internal OptionsTab(string title, Transform content, Microsoft.Extensions.Logging.ILogger logger, ScrollRect pageScrollRect = null)
        {
            Title = title;
            _content = content;
            _logger = logger;
            _pageScrollRect = pageScrollRect;
        }

        /// <summary>
        /// 이 탭 아래에 서브 탭을 더하고 돌려줌. 서브 탭 버튼은 탭 줄 아래 줄에 더한 순서대로 붙고, 처음 더한 서브 탭이 먼저 보임.
        /// OptionsPanel.AddTab으로 만든 탭에서만 쓸 수 있으며, Settings 탭과 서브 탭에서 부르면 InvalidOperationException을 던짐.
        /// </summary>
        public OptionsTab AddSubTab(string title)
        {
            return AddSubTab(title, SubTabButtonWidth);
        }

        /// <summary>
        /// 버튼 너비를 정해 서브 탭을 더함. Settings 탭이 서브 탭 버튼을 한 줄에 모두 보이려고 좁게 만드는 데 씀.
        /// </summary>
        internal OptionsTab AddSubTab(string title, float buttonWidth)
        {
            if (string.IsNullOrEmpty(title)) throw new ArgumentException("title must not be empty.", nameof(title));
            if (!_pageScrollRect)
            {
                throw new InvalidOperationException("Sub tabs can be added only to a tab made with OptionsPanel.AddTab (not to the Settings tab or another sub tab).");
            }

            if (_subTabs == null)
            {
                CreateSubTabStrip();
            }

            int index = _subTabs.Count;
            Button button = OptionsUi.CreateButton("SubTab", _subTabBar, title, SubTabFontSize, () => SelectSubTab(index));
            OptionsUi.AddLayout((RectTransform)button.transform, buttonWidth, SubTabButtonHeight);

            RectTransform page = OptionsUi.CreateRect(title, _subPages);
            OptionsUi.AddVerticalLayout(page, 0, 8f);

            bool isActive = index == _activeSubTabIndex;
            page.gameObject.SetActive(isActive);
            Image buttonImage = (Image)button.targetGraphic;
            buttonImage.color = isActive ? OptionsUi.ActiveTabColor : OptionsUi.ButtonColor;

            OptionsTab subTab = new OptionsTab(title, page, _logger);
            subTab._parentTab = this;
            _subTabs.Add(new SubTabEntry(subTab, page.gameObject, buttonImage));
            return subTab;
        }

        /// <summary>
        /// 켜기·끄기 항목을 더함.
        /// </summary>
        public void AddToggle(string label, Func<bool> getter, Action<bool> setter)
        {
            ThrowIfNull(getter, nameof(getter));
            ThrowIfNull(setter, nameof(setter));

            RectTransform control = OptionsUi.CreateRow(_content, label, out GameObject row);
            Toggle toggle = OptionsUi.CreateToggle(control);
            ToggleItem item = new ToggleItem(row, toggle, getter);
            toggle.onValueChanged.AddListener(value => setter(value));
            AddItem(item);
        }

        /// <summary>
        /// min부터 max까지 끌어서 정하는 항목을 더함(볼륨처럼 연속된 값). 값은 소수 둘째 자리까지 보여 주고,
        /// setter에도 보이는 만큼만 넘기도록 소수 둘째 자리로 반올림한 뒤 범위 안으로 잘라 넘김.
        /// </summary>
        public void AddSlider(string label, float min, float max, Func<float> getter, Action<float> setter)
        {
            ThrowIfNull(getter, nameof(getter));
            ThrowIfNull(setter, nameof(setter));
            if (!(min < max)) throw new ArgumentException("min must be less than max.", nameof(max));

            RectTransform control = OptionsUi.CreateRow(_content, label, out GameObject row);
            Slider slider = OptionsUi.CreateSlider(control, OptionsUi.ControlWidth - 100f);
            slider.minValue = min;
            slider.maxValue = max;
            Text valueText = OptionsUi.CreateValueText(control, 92f);

            SliderItem item = new SliderItem(row, slider, valueText, getter);
            slider.onValueChanged.AddListener(value =>
            {
                setter(Mathf.Clamp(RoundToShown(value, ShownDecimals), min, max));
                // setter가 값을 다듬고 Refresh를 불렀으면 슬라이더가 이미 다듬은 값에 있으므로, 넘겨받은 값이 아니라 슬라이더 값을 보임.
                item.ShowValue(slider.value);
            });
            AddItem(item);
        }

        /// <summary>
        /// - / + 버튼으로 step씩 바꾸는 항목을 더함(시간·프레임처럼 정해진 간격의 숫자). 값은 min~max 안으로 자르고 step의 배수로 맞춤.
        /// step이 1 이상의 정수면 정수로, 아니면 소수 둘째 자리까지 보여 주며, setter에도 그 자릿수로 반올림한 값을 넘김.
        /// 그래서 step은 0.01보다 작게 잡지 않음(버튼으로 더한 값이 반올림되어 바뀌지 않음). 반올림한 뒤 범위로 자르므로 min·max도 보이는 자릿수로 잡음.
        /// </summary>
        public void AddStepper(string label, float min, float max, float step, Func<float> getter, Action<float> setter)
        {
            ThrowIfNull(getter, nameof(getter));
            ThrowIfNull(setter, nameof(setter));
            if (!(min < max)) throw new ArgumentException("min must be less than max.", nameof(max));
            if (!(step > 0f)) throw new ArgumentException("step must be greater than 0.", nameof(step));

            RectTransform control = OptionsUi.CreateRow(_content, label, out GameObject row);
            StepperItem item = new StepperItem(row, min, max, step, getter, setter);
            Button minus = OptionsUi.CreateButton("Minus", control, "-", 30, item.Decrease);
            OptionsUi.AddLayout((RectTransform)minus.transform, 56f, 44f);
            InputField field = OptionsUi.CreateNumberField(control, 140f, item.IsInteger);
            field.onEndEdit.AddListener(item.ApplyText);
            item.SetValueField(field);
            Button plus = OptionsUi.CreateButton("Plus", control, "+", 30, item.Increase);
            OptionsUi.AddLayout((RectTransform)plus.transform, 56f, 44f);
            AddItem(item);
        }

        /// <summary>
        /// 정해진 목록에서 하나를 고르는 항목을 더함(출력 장치, 모드 이름처럼 글자로 된 몇 가지 중 하나). 고른 글자 양옆의 &lt; &gt; 버튼으로
        /// 앞뒤 항목으로 넘기며, 끝에서 넘기면 반대쪽 끝으로 돌아감. getter·setter는 options의 번호(0부터)를 주고받음.
        /// getter가 범위 밖 번호를 주면 (none)으로 보이고, 그때 &gt;는 첫 항목, &lt;는 마지막 항목을 고름. options는 만들 때 복사해 둠.
        /// </summary>
        public void AddChoice(string label, IReadOnlyList<string> options, Func<int> getter, Action<int> setter)
        {
            ThrowIfNull(options, nameof(options));
            ThrowIfNull(getter, nameof(getter));
            ThrowIfNull(setter, nameof(setter));
            if (options.Count == 0) throw new ArgumentException("options must not be empty.", nameof(options));

            string[] copied = new string[options.Count];
            for (int i = 0; i < copied.Length; i++) copied[i] = options[i];

            RectTransform rowRect = CreateLabeledRow(label, OptionsUi.RowHeight, false, ChoiceLabelWidth);
            ChoiceItem item = new ChoiceItem(rowRect.gameObject, copied, getter, setter);
            Button previous = OptionsUi.CreateButton("Previous", rowRect, "<", OptionsUi.LabelFontSize, () => item.Step(-1));
            OptionsUi.AddLayout((RectTransform)previous.transform, ChoiceButtonWidth, 44f);

            RectTransform valueRect = OptionsUi.CreateRect("Value", rowRect);
            OptionsUi.AddLayout(valueRect, 0f, 44f, 1f);
            OptionsUi.AddImage(valueRect, OptionsUi.FieldColor, false);
            RectTransform textRect = OptionsUi.CreateRect("Text", valueRect);
            OptionsUi.Stretch(textRect, 8f);
            Text valueText = OptionsUi.AddText(textRect, string.Empty, TextValueFontSize, TextAnchor.MiddleCenter, OptionsUi.TextColor);
            valueText.resizeTextForBestFit = true;
            valueText.resizeTextMinSize = TextValueMinFontSize;
            valueText.resizeTextMaxSize = TextValueFontSize;
            item.SetValueText(valueText);

            Button next = OptionsUi.CreateButton("Next", rowRect, ">", OptionsUi.LabelFontSize, () => item.Step(1));
            OptionsUi.AddLayout((RectTransform)next.transform, ChoiceButtonWidth, 44f);
            AddItem(item);
        }

        /// <summary>
        /// 누르면 onClick을 부르는 버튼 항목을 더함.
        /// </summary>
        public void AddButton(string label, Action onClick)
        {
            ThrowIfNull(onClick, nameof(onClick));

            RectTransform rowRect = OptionsUi.CreateRect("Row", _content);
            OptionsUi.AddLayout(rowRect, 0f, OptionsUi.RowHeight);
            OptionsUi.AddHorizontalLayout(rowRect, 0f, TextAnchor.MiddleLeft);
            Button button = OptionsUi.CreateButton("Button", rowRect, label, OptionsUi.LabelFontSize, () => onClick());
            OptionsUi.AddLayout((RectTransform)button.transform, 0f, OptionsUi.RowHeight - 8f, 1f);
            AddItem(new ButtonItem(rowRect.gameObject));
        }

        /// <summary>
        /// 값을 보여 주기만 하는 글자 항목을 더함. 패널에서 바꿀 수 없는 값(주소, 경로, 버전 등)을 확인하는 데 씀.
        /// 긴 값은 두 줄까지 접고 그래도 넘치면 글자를 줄이며, 빈 값은 (empty)로 보임.
        /// </summary>
        public void AddText(string label, Func<string> getter)
        {
            ThrowIfNull(getter, nameof(getter));

            RectTransform rowRect = OptionsUi.CreateRect("Row", _content);
            OptionsUi.AddLayout(rowRect, 0f, OptionsUi.RowHeight);
            OptionsUi.AddHorizontalLayout(rowRect, 12f, TextAnchor.MiddleLeft);

            RectTransform labelRect = OptionsUi.CreateRect("Label", rowRect);
            OptionsUi.AddLayout(labelRect, TextLabelWidth, OptionsUi.RowHeight);
            OptionsUi.AddText(labelRect, label, OptionsUi.LabelFontSize, TextAnchor.MiddleLeft, OptionsUi.TextColor);

            RectTransform valueRect = OptionsUi.CreateRect("Value", rowRect);
            OptionsUi.AddLayout(valueRect, 0f, OptionsUi.RowHeight, 1f);
            Text valueText = OptionsUi.AddText(valueRect, string.Empty, TextValueFontSize, TextAnchor.MiddleLeft, OptionsUi.MutedTextColor);
            valueText.resizeTextForBestFit = true;
            valueText.resizeTextMinSize = TextValueMinFontSize;
            valueText.resizeTextMaxSize = TextValueFontSize;

            AddItem(new TextItem(rowRect.gameObject, valueText, getter));
        }

        /// <summary>
        /// 글자를 적어 바꾸는 입력 칸 항목을 더함(주소·이름·목록처럼 숫자가 아닌 값). lines가 2 이상이면 그 줄 수만큼 높고 Enter로 줄을 바꾸는 여러 줄 칸임.
        /// 한 줄 칸의 Enter나 칸 밖을 누르면(다른 버튼·탭·패널 닫기 포함, 여러 줄 칸의 Enter는 줄바꿈) setter를 부르며, Escape로 취소했거나 글자가 보이던 그대로거나 지금 값과 같으면 부르지 않음.
        /// 적는 동안에는 패널이 항목을 다시 그려도 적던 글자를 덮지 않고, 패널 토글 키도 패널을 닫지 않음.
        /// </summary>
        public void AddInput(string label, Func<string> getter, Action<string> setter, int lines = 1)
        {
            ThrowIfNull(getter, nameof(getter));
            ThrowIfNull(setter, nameof(setter));
            if (lines < 1) throw new ArgumentOutOfRangeException(nameof(lines), "lines must be 1 or more.");

            bool isMultiLine = lines > 1;
            float fieldHeight = isMultiLine ? lines * InputLineHeight + InputPadding : 44f;
            RectTransform rowRect = CreateLabeledRow(label, Mathf.Max(OptionsUi.RowHeight, fieldHeight + 12f), isMultiLine);
            InputField field = OptionsUi.CreateTextField(rowRect, fieldHeight, isMultiLine);

            InputItem item = new InputItem(rowRect.gameObject, field, getter, setter);
            field.onEndEdit.AddListener(item.ApplyText);
            AddItem(item);
        }

        /// <summary>
        /// API 키·비밀번호처럼 남에게 보이면 안 되는 글자를 적는 한 줄 입력 칸 항목을 더함. 값은 ●로 가려 보이고 가린 동안은 복사할 수 없음.
        /// 옆의 눈 버튼을 누르면 글자를 보이고 다시 누르면 가리며, 줄이 숨으면(패널 닫기, 다른 탭·서브 탭 고르기) 다시 가림.
        /// 적용 방식은 AddInput과 같음. 값을 로그에 남기지 않는 일은 setter가 맡음.
        /// </summary>
        public void AddSecretInput(string label, Func<string> getter, Action<string> setter)
        {
            ThrowIfNull(getter, nameof(getter));
            ThrowIfNull(setter, nameof(setter));

            RectTransform rowRect = CreateLabeledRow(label, OptionsUi.RowHeight, false);
            InputField field = OptionsUi.CreateTextField(rowRect, 44f, false);
            field.asteriskChar = SecretChar;
            field.contentType = InputField.ContentType.Password;
            InputItem item = new InputItem(rowRect.gameObject, field, getter, setter);
            field.onEndEdit.AddListener(item.ApplyText);

            Button reveal = OptionsUi.CreateButton("Reveal", rowRect, string.Empty, OptionsUi.LabelFontSize, item.ToggleReveal);
            OptionsUi.AddLayout((RectTransform)reveal.transform, RevealButtonSize, RevealButtonSize);
            RectTransform iconRect = OptionsUi.CreateRect("Icon", reveal.transform);
            OptionsUi.Stretch(iconRect, 6f);
            Image icon = OptionsUi.AddImage(iconRect, OptionsUi.TextColor, false);
            icon.preserveAspect = true;
            item.SetRevealButton((Image)reveal.targetGraphic, icon);

            OptionsRowEvents events = rowRect.gameObject.AddComponent<OptionsRowEvents>();
            events.VisibleChanged = isVisible =>
            {
                if (!isVisible) item.Conceal();
            };
            AddItem(item);
        }

        /// <summary>
        /// 카메라 화면처럼 계속 바뀌는 그림을 보여 주는 칸을 더하고 그 RawImage를 돌려줌. 값만 보고 알기 어려운 영역·위치를 그림을 보며 맞출 때 씀.
        /// 줄이 보이는 동안 매 프레임(LateUpdate) getter로 그림을 받아, height 높이의 검은 칸 안에 비율을 지켜 맞춰 보임. null이면 (no image)를 보임.
        /// getter는 매 프레임 불리므로 만들어 둔 Texture를 돌려주기만 해야 하며, 예외를 던지면 한 번만 오류를 남기고 (no image)를 보임.
        /// 돌려준 RawImage의 uvRect로 좌우를 뒤집거나, 그 아래에 UI를 더해 그림 위에 겹쳐 그릴 수 있음(그림이 없으면 함께 숨음).
        /// visibleChanged는 줄이 보이기 시작하면 true, 숨으면(패널 닫기, 다른 탭·서브 탭 고르기) false로 불려, 보일 때만 켤 카메라 등을 켜고 끄는 데 씀.
        /// </summary>
        public RawImage AddPreview(string label, Func<Texture> getter, float height, Action<bool> visibleChanged = null)
        {
            ThrowIfNull(getter, nameof(getter));
            if (!(height >= PreviewMinHeight)) throw new ArgumentOutOfRangeException(nameof(height), "height must be " + PreviewMinHeight + " or more.");

            bool hasLabel = !string.IsNullOrEmpty(label);
            RectTransform rowRect = OptionsUi.CreateRect("Row", _content);
            OptionsUi.AddLayout(rowRect, 0f, height + (hasLabel ? PreviewLabelHeight + 6f : 0f));
            OptionsUi.AddVerticalLayout(rowRect, 0, 6f);

            if (hasLabel)
            {
                RectTransform labelRect = OptionsUi.CreateRect("Label", rowRect);
                OptionsUi.AddLayout(labelRect, 0f, PreviewLabelHeight);
                OptionsUi.AddText(labelRect, label, OptionsUi.LabelFontSize, TextAnchor.MiddleLeft, OptionsUi.TextColor);
            }

            RectTransform boxRect = OptionsUi.CreateRect("Preview", rowRect);
            OptionsUi.AddLayout(boxRect, 0f, height);
            OptionsUi.AddImage(boxRect, Color.black, false);
            boxRect.gameObject.AddComponent<RectMask2D>();

            RectTransform noImageRect = OptionsUi.CreateRect("NoImage", boxRect);
            OptionsUi.Stretch(noImageRect);
            OptionsUi.AddText(noImageRect, NoImageText, OptionsUi.LabelFontSize, TextAnchor.MiddleCenter, OptionsUi.MutedTextColor);

            RectTransform imageRect = OptionsUi.CreateRect("Image", boxRect);
            RawImage image = imageRect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            AspectRatioFitter fitter = imageRect.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            imageRect.gameObject.SetActive(false);

            PreviewItem item = new PreviewItem(rowRect.gameObject, image, fitter, noImageRect.gameObject, getter, this);
            OptionsRowEvents events = rowRect.gameObject.AddComponent<OptionsRowEvents>();
            events.Updated = item.Refresh;
            events.VisibleChanged = visibleChanged;
            // 보이는 탭에 더했으면 OnEnable이 콜백을 넣기 전에 지나갔으므로 직접 알림. getter가 준비된 값을 쓰도록 AddItem(첫 Refresh)보다 먼저 부르고,
            // OnEnable 경로처럼 예외는 남기고 넘어감.
            if (visibleChanged != null && rowRect.gameObject.activeInHierarchy)
            {
                try
                {
                    visibleChanged(true);
                }
                catch (Exception exception)
                {
                    LogItemError(exception, $"Visibility callback of preview in tab '{Title}' threw.");
                }
            }

            AddItem(item);
            return image;
        }

        /// <summary>
        /// 이 탭의 모든 항목을 getter로 읽은 값으로 다시 그림. 이때 setter는 부르지 않으며, 적는 중인 입력 칸은 그대로 둠.
        /// 패널을 열거나 탭을 고를 때 패널이 부르고, 그 사이에 항목의 콜백이나 비동기 작업이 같은 탭의 다른 값을 바꾸면 프로젝트가 부름.
        /// 프로젝트 getter 하나가 예외를 던져도 나머지 항목과 패널 열기(Settings.json 읽기)가 멈추지 않도록 항목마다 오류를 남기고 넘어감.
        /// 서브 탭이 있으면 지금 보이는 서브 탭의 항목도 다시 그림. 서브 탭에서 부르면 그 서브 탭의 항목만 다시 그림.
        /// SettingsTab에서 부르면 프로젝트가 더한 항목만 다시 그리고, Settings.json 항목의 저장 안 한 값은 그대로 둠.
        /// </summary>
        public void Refresh()
        {
            // 비동기 작업이 끝난 뒤 부르는 사이에 패널이 파괴됐으면 그릴 화면이 없음.
            if (!_content) return;

            RefreshItems();

            if (_subTabs != null && _subTabs.Count > 0)
            {
                _subTabs[_activeSubTabIndex].Tab.Refresh();
            }
        }

        /// <summary>이 탭에 직접 더한 항목이 있는지. 서브 탭 항목은 세지 않음.</summary>
        internal bool HasItems => _items.Count > 0;

        /// <summary>
        /// subTab의 서브 탭 버튼을 보이거나 숨김. 항목이 없는 서브 탭(Settings 탭의 Project)을 숨기는 데 씀.
        /// 숨기는 서브 탭이 골라져 있으면 첫 서브 탭을 고름.
        /// </summary>
        internal void SetSubTabVisible(OptionsTab subTab, bool isVisible)
        {
            if (_subTabs == null) return;

            for (int i = 0; i < _subTabs.Count; i++)
            {
                if (_subTabs[i].Tab != subTab) continue;

                _subTabs[i].ButtonImage.gameObject.SetActive(isVisible);
                if (!isVisible && i == _activeSubTabIndex && _subTabs.Count > 1)
                {
                    SelectSubTab(0);
                }

                return;
            }
        }

        /// <summary>
        /// 패널이 이 탭을 골랐는지 알림. 고른 탭의 서브 탭 줄만 보이게 함.
        /// </summary>
        internal void SetSelected(bool isSelected)
        {
            _isSelected = isSelected;

            if (_subTabStrip)
            {
                _subTabStrip.SetActive(isSelected);
            }
        }

        /// <summary>
        /// 이 탭에 직접 더한 항목을 getter로 읽은 값으로 다시 그림.
        /// </summary>
        private void RefreshItems()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                try
                {
                    _items[i].Refresh();
                }
                catch (Exception exception)
                {
                    if (_logger != null)
                    {
                        _logger.ZLogError(exception, $"[OptionsTab] Getter of option #{i + 1} in tab '{Title}' threw, so its value is not shown.");
                    }
                    else
                    {
                        Debug.LogException(exception);
                    }
                }
            }
        }

        /// <summary>
        /// 모든 항목을 지움. Settings 탭이 파일을 다시 읽을 때 기본 항목을 새로 만들려고 씀.
        /// </summary>
        internal void Clear()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                UnityEngine.Object.Destroy(_items[i].Row);
            }

            _items.Clear();
        }

        /// <summary>
        /// 만든 항목을 목록에 넣고 지금 값으로 한 번 그림. 서브 탭을 만든 뒤에 더한 항목도 서브 탭 내용 위에 오도록 서브 탭 내용을 맨 아래로 내림.
        /// </summary>
        private void AddItem(OptionItem item)
        {
            _items.Add(item);

            // 숨겨 둔 서브 탭(항목이 없던 Settings 탭의 Project)에 패널이 열린 동안 첫 항목을 더해도 바로 버튼이 보이게 함.
            if (_items.Count == 1 && _parentTab != null)
            {
                _parentTab.SetSubTabVisible(this, true);
            }

            if (_subPages)
            {
                _subPages.SetAsLastSibling();
            }

            item.Refresh();
        }

        /// <summary>
        /// 서브 탭 줄(세로 스크롤 영역 바로 위)과 서브 탭 페이지를 담을 칸(이 탭 페이지의 맨 아래)을 만듦. 첫 서브 탭을 더할 때 한 번 불림.
        /// </summary>
        private void CreateSubTabStrip()
        {
            Transform scrollView = _pageScrollRect.transform;
            _subTabBar = OptionsUi.CreateTabStrip("SubTabs", scrollView.parent, SubTabStripHeight, out _subTabStrip, out ScrollRect _);
            _subTabStrip.transform.SetSiblingIndex(scrollView.GetSiblingIndex());
            _subTabStrip.SetActive(_isSelected);

            _subPages = OptionsUi.CreateRect("SubPages", _content);
            OptionsUi.AddVerticalLayout(_subPages, 0, 8f);

            _subTabs = new List<SubTabEntry>();
        }

        /// <summary>
        /// 고른 서브 탭의 페이지만 보이고, 그 위에 늘 보이는 탭 항목과 고른 서브 탭 항목을 다시 그린 뒤 스크롤을 맨 위로 올림.
        /// </summary>
        private void SelectSubTab(int index)
        {
            _activeSubTabIndex = index;

            for (int i = 0; i < _subTabs.Count; i++)
            {
                bool isActive = i == index;
                _subTabs[i].Page.SetActive(isActive);
                _subTabs[i].ButtonImage.color = isActive ? OptionsUi.ActiveTabColor : OptionsUi.ButtonColor;
            }

            RefreshItems();
            _subTabs[index].Tab.Refresh();
            _pageScrollRect.verticalNormalizedPosition = 1f;
        }

        /// <summary>
        /// 왼쪽에 고정 너비 항목 이름을 두고 오른쪽을 남은 너비로 쓰는 줄을 만듦(입력 칸이 넓게 보이도록). isTall이면 이름을 위쪽에 붙임.
        /// </summary>
        private RectTransform CreateLabeledRow(string label, float height, bool isTall, float labelWidth = TextLabelWidth)
        {
            TextAnchor alignment = isTall ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            RectTransform rowRect = OptionsUi.CreateRect("Row", _content);
            OptionsUi.AddLayout(rowRect, 0f, height);
            OptionsUi.AddHorizontalLayout(rowRect, 12f, alignment);

            RectTransform labelRect = OptionsUi.CreateRect("Label", rowRect);
            OptionsUi.AddLayout(labelRect, labelWidth, isTall ? OptionsUi.RowHeight : height);
            OptionsUi.AddText(labelRect, label, OptionsUi.LabelFontSize, TextAnchor.MiddleLeft, OptionsUi.TextColor);
            return rowRect;
        }

        /// <summary>
        /// 항목 getter·콜백이 던진 예외를 로거(없으면 콘솔)에 남김.
        /// </summary>
        private void LogItemError(Exception exception, string message)
        {
            if (_logger != null)
            {
                _logger.ZLogError(exception, $"[OptionsTab] {message}");
            }
            else
            {
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// 인자가 null이면 바로 ArgumentNullException을 던짐. 항목을 만든 뒤 조작할 때가 아니라 연결하는 자리에서 잘못을 알리기 위함임.
        /// </summary>
        private static void ThrowIfNull(object value, string name)
        {
            if (value == null) throw new ArgumentNullException(name);
        }

        /// <summary>
        /// 값을 화면에 보이는 소수 자릿수로 반올림함(.5는 0에서 먼 쪽으로). 보이는 값과 setter가 받는 값을 맞추기 위함임.
        /// </summary>
        private static float RoundToShown(float value, int decimals)
        {
            return (float)Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// 서브 탭 하나의 OptionsTab, 페이지, 버튼 배경.
        /// </summary>
        private sealed class SubTabEntry
        {
            public readonly OptionsTab Tab;
            public readonly GameObject Page;
            public readonly Image ButtonImage;

            /// <summary>
            /// 서브 탭, 페이지, 버튼 배경으로 구성함.
            /// </summary>
            public SubTabEntry(OptionsTab tab, GameObject page, Image buttonImage)
            {
                Tab = tab;
                Page = page;
                ButtonImage = buttonImage;
            }
        }

        /// <summary>
        /// 항목 한 줄. 줄 오브젝트와 화면을 다시 그리는 방법을 가짐.
        /// </summary>
        private abstract class OptionItem
        {
            /// <summary>이 항목의 줄 오브젝트.</summary>
            public GameObject Row { get; }

            /// <summary>
            /// 줄 오브젝트로 항목을 구성함.
            /// </summary>
            protected OptionItem(GameObject row)
            {
                Row = row;
            }

            /// <summary>
            /// getter로 읽은 값으로 화면을 다시 그림.
            /// </summary>
            public abstract void Refresh();
        }

        /// <summary>
        /// 켜기·끄기 항목.
        /// </summary>
        private sealed class ToggleItem : OptionItem
        {
            private readonly Toggle _toggle;
            private readonly Func<bool> _getter;

            /// <summary>
            /// 줄, Toggle, getter로 구성함.
            /// </summary>
            public ToggleItem(GameObject row, Toggle toggle, Func<bool> getter) : base(row)
            {
                _toggle = toggle;
                _getter = getter;
            }

            /// <summary>
            /// 이벤트 없이 Toggle을 getter 값으로 맞춤.
            /// </summary>
            public override void Refresh()
            {
                _toggle.SetIsOnWithoutNotify(_getter());
            }
        }

        /// <summary>
        /// 끌어서 정하는 항목.
        /// </summary>
        private sealed class SliderItem : OptionItem
        {
            private readonly Slider _slider;
            private readonly Text _valueText;
            private readonly Func<float> _getter;

            /// <summary>
            /// 줄, Slider, 값 글자, getter로 구성함.
            /// </summary>
            public SliderItem(GameObject row, Slider slider, Text valueText, Func<float> getter) : base(row)
            {
                _slider = slider;
                _valueText = valueText;
                _getter = getter;
            }

            /// <summary>
            /// 이벤트 없이 Slider를 getter 값으로 맞추고 값 글자를 고침.
            /// </summary>
            public override void Refresh()
            {
                float value = _getter();
                _slider.SetValueWithoutNotify(value);
                ShowValue(_slider.value);
            }

            /// <summary>
            /// 값 글자를 소수 둘째 자리까지 보여 줌. setter에 넘기는 값과 같게 반올림한 값을 그림.
            /// </summary>
            public void ShowValue(float value)
            {
                _valueText.text = RoundToShown(value, ShownDecimals).ToString(SliderFormat, CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// - / + 버튼으로 바꾸는 항목.
        /// </summary>
        private sealed class StepperItem : OptionItem
        {
            private readonly Func<float> _getter;
            private readonly Action<float> _setter;
            private readonly string _format;
            private InputField _valueField;
            private string _shownText;
            private readonly float _min;
            private readonly float _max;
            private readonly float _step;
            private readonly int _decimals;

            /// <summary>
            /// 줄, 범위, 간격, getter·setter로 구성함. 값 입력 칸은 버튼 사이에 만든 뒤 SetValueField로 넘김.
            /// </summary>
            public StepperItem(GameObject row, float min, float max, float step, Func<float> getter, Action<float> setter) : base(row)
            {
                _min = min;
                _max = max;
                _step = step;
                _getter = getter;
                _setter = setter;
                IsInteger = step >= 1f && Mathf.Approximately(step, Mathf.Round(step));
                _decimals = IsInteger ? 0 : ShownDecimals;
                _format = IsInteger ? "0" : StepperFormat;
            }

            /// <summary>간격이 정수라 값을 정수로 보이고 정수로만 입력받는지 여부.</summary>
            public bool IsInteger { get; }

            /// <summary>
            /// 값을 보이고 직접 입력받을 칸을 정함.
            /// </summary>
            public void SetValueField(InputField valueField)
            {
                _valueField = valueField;
            }

            /// <summary>
            /// 입력 칸에 적은 글자를 값으로 적용함. 버튼과 달리 step의 배수로 맞추지 않고, 보이는 자릿수(정수 항목은 정수,
            /// 아니면 소수 둘째 자리)로 반올림한 뒤 범위 안으로 자름.
            /// Escape로 취소했거나, 숫자가 아니거나 비어 있거나, 보이던 글자 그대로면 값을 바꾸지 않고 다시 그림.
            /// 보이던 글자와 비교하는 것은 반올림해 보이던 값(7.5를 8로 표시)이나 칸을 누른 사이 밖에서 바뀐 값이,
            /// 칸을 눌렀다 나가기만 해도 보이던 값으로 바뀌지 않게 하기 위함임.
            /// </summary>
            public void ApplyText(string text)
            {
                // 취소하면 InputField가 입력 시작 때의 글자로 알림. 그 사이 값이 밖에서 바뀌었어도 예전 값으로 되돌리지 않게 함.
                if (_valueField && _valueField.wasCanceled)
                {
                    Show();
                    return;
                }

                string normalized = text == null ? string.Empty : text.Trim().Replace(',', '.');
                bool isNumber = float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    && !float.IsNaN(value) && !float.IsInfinity(value);

                if (isNumber && normalized != _shownText)
                {
                    _setter(Mathf.Clamp(RoundToShown(value, _decimals), _min, _max));
                }

                Show();
            }

            /// <summary>
            /// 값을 step만큼 줄임.
            /// </summary>
            public void Decrease()
            {
                Apply(_getter() - _step);
            }

            /// <summary>
            /// 값을 step만큼 늘림.
            /// </summary>
            public void Increase()
            {
                Apply(_getter() + _step);
            }

            /// <summary>
            /// getter 값을 입력 칸에 보임. 적는 중에는 적던 숫자를 덮지 않도록 그대로 둠.
            /// </summary>
            public override void Refresh()
            {
                if (_valueField && _valueField.isFocused) return;

                Show();
            }

            /// <summary>
            /// 값을 step의 배수로 맞추고 보이는 자릿수로 반올림한 뒤 범위 안으로 잘라 setter에 넘기고 다시 그림.
            /// 0.1 같은 간격을 더해 가며 생기는 부동소수점 오차(0.30000001 등)가 남지 않게 배수로 맞추고 반올림함.
            /// </summary>
            private void Apply(float value)
            {
                float snapped = Mathf.Round(value / _step) * _step;
                _setter(Mathf.Clamp(RoundToShown(snapped, _decimals), _min, _max));
                Show();
            }

            /// <summary>
            /// getter 값을 입력 칸에 보여 주고 그 글자를 기억함. 이때 onEndEdit 등 알림은 보내지 않음.
            /// </summary>
            private void Show()
            {
                if (!_valueField) return;

                _valueField.SetTextWithoutNotify(_getter().ToString(_format, CultureInfo.InvariantCulture));
                // 칸의 글자 수 제한으로 잘릴 수 있어, 넣은 글자가 아니라 칸에 남은 글자를 기억함.
                _shownText = _valueField.text;
            }
        }

        /// <summary>
        /// 목록에서 하나를 고르는 항목.
        /// </summary>
        private sealed class ChoiceItem : OptionItem
        {
            private readonly string[] _options;
            private readonly Func<int> _getter;
            private readonly Action<int> _setter;
            private Text _valueText;

            /// <summary>
            /// 줄, 고를 목록, getter·setter로 구성함. 값 글자는 버튼 사이에 만든 뒤 SetValueText로 넘김.
            /// </summary>
            public ChoiceItem(GameObject row, string[] options, Func<int> getter, Action<int> setter) : base(row)
            {
                _options = options;
                _getter = getter;
                _setter = setter;
            }

            /// <summary>
            /// 고른 항목을 보일 글자를 정함.
            /// </summary>
            public void SetValueText(Text valueText)
            {
                _valueText = valueText;
            }

            /// <summary>
            /// 지금 번호에서 delta(1 또는 -1)만큼 넘긴 항목을 고르고 다시 그림. 끝을 넘으면 반대쪽 끝으로 돌아감.
            /// </summary>
            public void Step(int delta)
            {
                int count = _options.Length;
                int index = _getter();
                index = index < 0 || index >= count
                    ? (delta > 0 ? 0 : count - 1)
                    : ((index + delta) % count + count) % count;

                _setter(index);
                Refresh();
            }

            /// <summary>
            /// getter 번호의 항목을 보임. 범위 밖이면 (none)을 보임.
            /// </summary>
            public override void Refresh()
            {
                if (!_valueText) return;

                int index = _getter();
                _valueText.text = index >= 0 && index < _options.Length ? _options[index] : NoChoiceText;
            }
        }

        /// <summary>
        /// 값을 보여 주기만 하는 글자 항목.
        /// </summary>
        private sealed class TextItem : OptionItem
        {
            private readonly Text _valueText;
            private readonly Func<string> _getter;

            /// <summary>
            /// 줄, 값 글자, getter로 구성함.
            /// </summary>
            public TextItem(GameObject row, Text valueText, Func<string> getter) : base(row)
            {
                _valueText = valueText;
                _getter = getter;
            }

            /// <summary>
            /// getter 값을 글자로 보임. 비어 있으면 (empty)로 보임.
            /// </summary>
            public override void Refresh()
            {
                string value = _getter();
                _valueText.text = string.IsNullOrEmpty(value) ? EmptyValueText : value;
            }
        }

        /// <summary>
        /// 글자 입력 칸 항목. 비밀 값 칸이면 눈 버튼으로 보이고 가림.
        /// </summary>
        private sealed class InputItem : OptionItem
        {
            private readonly InputField _field;
            private readonly Func<string> _getter;
            private readonly Action<string> _setter;
            private Image _revealBackground;
            private Image _revealIcon;
            private string _shownText;
            private bool _isRevealed;

            /// <summary>
            /// 줄, 입력 칸, getter·setter로 구성함.
            /// </summary>
            public InputItem(GameObject row, InputField field, Func<string> getter, Action<string> setter) : base(row)
            {
                _field = field;
                _getter = getter;
                _setter = setter;
            }

            /// <summary>
            /// 비밀 값 칸의 눈 버튼 배경과 아이콘을 정하고 가린 모양으로 그림.
            /// </summary>
            public void SetRevealButton(Image background, Image icon)
            {
                _revealBackground = background;
                _revealIcon = icon;
                ShowRevealState();
            }

            /// <summary>
            /// 칸에 적은 글자를 적용함. Escape로 취소했거나 보이던 글자 또는 지금 값과 같으면 setter를 부르지 않고 지금 값으로 다시 그림.
            /// 보이던 글자와도 비교하는 것은 칸을 누르기만 한 사이 밖에서 바뀐 값을 예전 값으로 되돌리지 않기 위함임.
            /// </summary>
            public void ApplyText(string text)
            {
                // 취소하면 InputField가 입력 시작 때의 글자로 알림. 그 사이 값이 밖에서 바뀌었어도 예전 값으로 되돌리지 않게 함.
                if (!_field.wasCanceled)
                {
                    string value = text ?? string.Empty;
                    if (value != _shownText && value != (_getter() ?? string.Empty)) _setter(value);
                }

                Show();
            }

            /// <summary>
            /// getter 값을 칸에 보임. 적는 중에는 적던 글자를 덮지 않도록 그대로 둠.
            /// </summary>
            public override void Refresh()
            {
                if (_field.isFocused) return;

                Show();
            }

            /// <summary>
            /// 비밀 값을 보이거나 다시 가림.
            /// </summary>
            public void ToggleReveal()
            {
                SetRevealed(!_isRevealed);
            }

            /// <summary>
            /// 보이던 비밀 값을 다시 가림.
            /// </summary>
            public void Conceal()
            {
                if (_isRevealed) SetRevealed(false);
            }

            private void SetRevealed(bool isRevealed)
            {
                _isRevealed = isRevealed;
                _field.contentType = isRevealed ? InputField.ContentType.Standard : InputField.ContentType.Password;
                // 적는 중이 아니어도 보이는 글자(● 또는 원래 글자)를 바로 바꿈.
                _field.ForceLabelUpdate();
                ShowRevealState();
            }

            private void ShowRevealState()
            {
                if (!_revealIcon) return;

                _revealIcon.sprite = OptionsUi.GetEyeSprite(_isRevealed);
                _revealBackground.color = _isRevealed ? OptionsUi.ActiveTabColor : OptionsUi.ButtonColor;
            }

            /// <summary>
            /// getter 값을 칸에 보여 주고 그 글자를 기억함. 이때 onEndEdit 등 알림은 보내지 않음.
            /// 한 줄 칸은 줄바꿈을 빼는 등 칸이 글자를 다듬을 수 있어, 넣은 값이 아니라 칸에 남은 글자를 기억함.
            /// </summary>
            private void Show()
            {
                _field.SetTextWithoutNotify(_getter() ?? string.Empty);
                _shownText = _field.text;
            }
        }

        /// <summary>
        /// 그림 미리보기 항목. 줄이 보이는 동안 매 프레임 getter로 그림을 받음.
        /// </summary>
        private sealed class PreviewItem : OptionItem
        {
            private readonly RawImage _image;
            private readonly AspectRatioFitter _fitter;
            private readonly GameObject _noImage;
            private readonly Func<Texture> _getter;
            private readonly OptionsTab _tab;
            private bool _hasLoggedError;

            /// <summary>
            /// 줄, RawImage와 비율 맞춤, (no image) 글자, getter, 오류를 남길 탭으로 구성함.
            /// </summary>
            public PreviewItem(GameObject row, RawImage image, AspectRatioFitter fitter, GameObject noImage, Func<Texture> getter, OptionsTab tab) : base(row)
            {
                _image = image;
                _fitter = fitter;
                _noImage = noImage;
                _getter = getter;
                _tab = tab;
            }

            /// <summary>
            /// getter의 그림을 비율대로 보이고, 없으면 그림(과 그 위에 겹친 UI)을 숨기고 (no image)를 보임.
            /// 매 프레임 불리므로 바뀐 값만 고침. getter 예외는 처음 한 번만 남김.
            /// 줄이 숨어 있으면(만들 때, 닫힌 패널·다른 탭) getter를 부르지 않음. visibleChanged(true)에서 준비하는 값을 getter가 쓰기 때문임.
            /// </summary>
            public override void Refresh()
            {
                if (!Row.activeInHierarchy) return;

                Texture texture;
                try
                {
                    texture = _getter();
                }
                catch (Exception exception)
                {
                    if (!_hasLoggedError)
                    {
                        _hasLoggedError = true;
                        _tab.LogItemError(exception, $"Getter of preview in tab '{_tab.Title}' threw, so no image is shown.");
                    }

                    texture = null;
                }

                bool hasImage = texture && texture.width > 0 && texture.height > 0;
                if (_image.texture != texture) _image.texture = texture;
                if (_image.gameObject.activeSelf != hasImage) _image.gameObject.SetActive(hasImage);
                if (_noImage.activeSelf == hasImage) _noImage.SetActive(!hasImage);
                if (!hasImage) return;

                float aspect = (float)texture.width / texture.height;
                if (!Mathf.Approximately(_fitter.aspectRatio, aspect)) _fitter.aspectRatio = aspect;
            }
        }

        /// <summary>
        /// 버튼 항목. 다시 그릴 값이 없음.
        /// </summary>
        private sealed class ButtonItem : OptionItem
        {
            /// <summary>
            /// 줄 오브젝트로 구성함.
            /// </summary>
            public ButtonItem(GameObject row) : base(row)
            {
            }

            /// <summary>
            /// 버튼은 보여 줄 값이 없으므로 아무것도 하지 않음.
            /// </summary>
            public override void Refresh()
            {
            }
        }
    }
}
