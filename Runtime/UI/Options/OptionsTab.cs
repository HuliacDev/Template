using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using ZLogger;

namespace HuliacDev.UI
{
    /// <summary>
    /// 옵션 패널의 탭 하나에 항목(토글·슬라이더·증감·버튼)을 더하는 창구.
    /// 항목은 값을 읽는 getter와 바꾸는 setter로 프로젝트 값에 연결하며, 패널을 열거나 탭을 고를 때마다 getter로 화면을 다시 채움.
    /// setter는 조작할 때 바로 불리므로, 값을 적용하거나 저장하는 일은 setter가 맡음(Settings 탭의 기본 항목만 저장 버튼으로 Settings.json에 씀).
    /// </summary>
    public sealed class OptionsTab
    {
        private const string EmptyValueText = "(empty)";
        private const float TextLabelWidth = 320f;
        private const int TextValueFontSize = 20;
        private const int TextValueMinFontSize = 12;

        private readonly List<OptionItem> _items = new List<OptionItem>();
        private readonly Transform _content;
        private readonly Microsoft.Extensions.Logging.ILogger _logger;

        /// <summary>탭 이름.</summary>
        public string Title { get; }

        /// <summary>
        /// 이름, 항목을 넣을 부모, 항목 오류를 남길 로거로 탭을 구성함. 패널이 만들며 프로젝트는 OptionsPanel.AddTab으로 받음.
        /// </summary>
        internal OptionsTab(string title, Transform content, Microsoft.Extensions.Logging.ILogger logger)
        {
            Title = title;
            _content = content;
            _logger = logger;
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
        /// min부터 max까지 끌어서 정하는 항목을 더함(볼륨처럼 연속된 값). 값은 소수 둘째 자리까지 보여 줌.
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
                setter(value);
                item.ShowValue(value);
            });
            AddItem(item);
        }

        /// <summary>
        /// - / + 버튼으로 step씩 바꾸는 항목을 더함(시간·프레임처럼 정해진 간격의 숫자). 값은 min~max 안으로 자르고 step의 배수로 맞춤.
        /// step이 1 이상의 정수면 정수로, 아니면 소수 둘째 자리까지 보여 줌.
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
        /// 모든 항목을 getter로 읽은 값으로 다시 그림. 이때 setter는 부르지 않음.
        /// 프로젝트 getter 하나가 예외를 던져도 나머지 항목과 패널 열기(Settings.json 읽기)가 멈추지 않도록 항목마다 오류를 남기고 넘어감.
        /// </summary>
        internal void Refresh()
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
        /// 만든 항목을 목록에 넣고 지금 값으로 한 번 그림.
        /// </summary>
        private void AddItem(OptionItem item)
        {
            _items.Add(item);
            item.Refresh();
        }

        /// <summary>
        /// 인자가 null이면 바로 ArgumentNullException을 던짐. 항목을 만든 뒤 조작할 때가 아니라 연결하는 자리에서 잘못을 알리기 위함임.
        /// </summary>
        private static void ThrowIfNull(object value, string name)
        {
            if (value == null) throw new ArgumentNullException(name);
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
            /// 값 글자를 소수 둘째 자리까지 보여 줌.
            /// </summary>
            public void ShowValue(float value)
            {
                _valueText.text = value.ToString("0.00", CultureInfo.InvariantCulture);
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
            private readonly float _min;
            private readonly float _max;
            private readonly float _step;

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
                _format = IsInteger ? "0" : "0.##";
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
            /// 입력 칸에 적은 글자를 값으로 적용함. 버튼과 달리 step의 배수로 맞추지 않고 범위 안으로만 자름(정수 항목은 정수로).
            /// Escape로 취소했거나, 숫자가 아니거나 비어 있거나, 보이던 글자 그대로면 값을 바꾸지 않고 다시 그림.
            /// 보이던 글자와 비교하는 것은 반올림해 보이던 값(7.5를 8로 표시)이 칸을 눌렀다 나가기만 해도 바뀌지 않게 하기 위함임.
            /// </summary>
            public void ApplyText(string text)
            {
                // 취소하면 InputField가 입력 시작 때의 글자로 알림. 그 사이 값이 밖에서 바뀌었어도 예전 값으로 되돌리지 않게 함.
                if (_valueField && _valueField.wasCanceled)
                {
                    Refresh();
                    return;
                }

                string normalized = text == null ? string.Empty : text.Trim().Replace(',', '.');
                bool isNumber = float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    && !float.IsNaN(value) && !float.IsInfinity(value);

                if (isNumber && normalized != _getter().ToString(_format, CultureInfo.InvariantCulture))
                {
                    if (IsInteger) value = Mathf.Round(value);
                    _setter(Mathf.Clamp(value, _min, _max));
                }

                Refresh();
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
            /// getter 값을 입력 칸에 보여 줌. 이때 onEndEdit 등 알림은 보내지 않음.
            /// </summary>
            public override void Refresh()
            {
                if (_valueField) _valueField.SetTextWithoutNotify(_getter().ToString(_format, CultureInfo.InvariantCulture));
            }

            /// <summary>
            /// 값을 step의 배수로 맞추고 범위 안으로 잘라 setter에 넘긴 뒤 다시 그림.
            /// 0.1 같은 간격을 더해 가며 생기는 부동소수점 오차가 쌓이지 않게 배수로 맞춤.
            /// </summary>
            private void Apply(float value)
            {
                float snapped = Mathf.Round(value / _step) * _step;
                _setter(Mathf.Clamp(snapped, _min, _max));
                Refresh();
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
