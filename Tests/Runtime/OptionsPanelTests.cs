using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using HuliacDev.Data;
using HuliacDev.UI;
using HuliacDev.Utils;
using R3;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 옵션 패널(OptionsPanel) 검증.
    ///
    /// 배경: 운영자가 O 키로 Settings.json 값을 바꾸고 저장함. 읽기에 실패한 파일을 기본값으로 덮어쓰면 현장 설정이 사라지므로
    /// 저장을 막아야 하고, 프로젝트가 더한 항목은 getter·setter로 연결되어 범위 안에서 바뀌어야 함.
    /// 실제 StreamingAssets/Settings.json을 건드리지 않도록 persistentDataPath의 테스트 전용 파일을 씀.
    /// </summary>
    public class OptionsPanelTests
    {
        private const string TestFileName = "OptionsPanelTests_Settings.json";

        private GameObject _canvas;
        private OptionsPanel _panel;
        private string _filePath;
        private bool _savedCursorVisible;

        /// <summary>
        /// 캔버스 아래에 테스트 파일을 쓰는 패널을 만들고 커서 상태를 저장함.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _savedCursorVisible = Cursor.visible;
            // 다른 테스트가 종료 요청 표시를 남겼으면 패널이 파일을 읽지 않으므로 지우고 시작함.
            QuitReason.Clear();
            _filePath = Path.Combine(Application.persistentDataPath, TestFileName);
            DeleteTestFile();

            _canvas = new GameObject("OptionsPanelTestCanvas");
            Canvas canvas = _canvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _panel = OptionsPanel.Create(_canvas.transform, null, TestFileName, JsonStorageLocation.PersistentData);
        }

        /// <summary>
        /// 캔버스와 테스트 파일을 지우고 커서 상태를 원래대로 돌림.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_canvas) Object.DestroyImmediate(_canvas);
            DeleteTestFile();
            Cursor.visible = _savedCursorVisible;
        }

        /// <summary>
        /// 미지정 값(-1, 0)은 실제로 쓰이는 기본값으로, 최소값보다 작은 값은 최소값으로 바뀌어야 함. 0이 '끔'인 응답 없음 판정은 0으로 남아야 함.
        /// </summary>
        [Test]
        public void 미지정_값을_실제로_쓰이는_기본값으로_바꾼다()
        {
            Settings omitted = JsonUtility.FromJson<Settings>("{}");
            OptionsPanel.ApplyEffectiveDefaults(omitted);

            Assert.AreEqual(3f, omitted.focusRestoreDelay, 0.001f);
            Assert.AreEqual(3f, omitted.focusRestoreRetryInterval, 0.001f);
            Assert.AreEqual(30f, omitted.autoRestart.hangRestartSeconds, 0.001f);
            Assert.AreEqual(5f, omitted.autoRestart.restartDelaySeconds, 0.001f);
            Assert.IsNotNull(omitted.sounds);

            Settings configured = JsonUtility.FromJson<Settings>(
                "{\"focusRestoreDelay\":0.5,\"autoRestart\":{\"enabled\":true,\"hangRestartSeconds\":0,\"restartDelaySeconds\":2}}");
            OptionsPanel.ApplyEffectiveDefaults(configured);

            Assert.AreEqual(1f, configured.focusRestoreDelay, 0.001f, "1초 미만 양수가 최소값으로 바뀌지 않음");
            Assert.AreEqual(0f, configured.autoRestart.hangRestartSeconds, 0.001f, "응답 없음 감지 끔(0)이 바뀜");
            Assert.AreEqual(2f, configured.autoRestart.restartDelaySeconds, 0.001f);
        }

        /// <summary>
        /// 파일을 읽으면 기본 항목이 생기고, 항목으로 바꾼 값과 바꾸지 않은 값이 저장한 파일에 그대로 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 읽은_값을_항목으로_바꾸고_저장하면_파일에_남는다() => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_filePath,
                "{\"resetTime\":90,\"alwaysOnTop\":true,\"sounds\":[{\"key\":\"bgm\",\"clipPath\":\"Sounds/bgm.mp3\",\"volume\":0.5}]}");

            bool isLoaded = await _panel.ReloadSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isLoaded, "Settings 파일을 읽지 못함");

            Toggle alwaysOnTop = FindControlInRow<Toggle>("alwaysOnTop");
            Assert.IsNotNull(alwaysOnTop, "alwaysOnTop 항목이 없음");
            // 기본값(false)과 다른 값으로 확인해야 항목이 파일 값을 읽었는지 알 수 있음.
            Assert.IsTrue(alwaysOnTop.isOn, "파일 값이 항목에 보이지 않음");
            Assert.IsNotNull(FindControlInRow<Slider>("sounds[bgm].volume"), "효과음 볼륨 항목이 없음");

            alwaysOnTop.isOn = false;
            Assert.IsFalse(_panel.EditingSettings.alwaysOnTop, "항목을 바꿔도 편집 중인 값이 바뀌지 않음");

            bool isSaved = await _panel.SaveSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isSaved, "저장하지 못함");

            Settings saved = JsonUtility.FromJson<Settings>(File.ReadAllText(_filePath));
            Assert.IsFalse(saved.alwaysOnTop);
            Assert.AreEqual(90f, saved.resetTime, 0.001f);
            Assert.AreEqual(0.5f, saved.sounds[0].volume, 0.001f);
            Assert.AreEqual("Sounds/bgm.mp3", saved.sounds[0].clipPath);
        });

        /// <summary>
        /// apiUrl은 글자 칸으로 파일 값을 보이고, 적은 주소는 앞뒤 공백을 지워 저장한 파일에 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator apiUrl을_글자_칸으로_고쳐_저장한다() => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_filePath, "{\"resetTime\":90,\"apiUrl\":\"http://old.example/log?msg=\"}");

            bool isLoaded = await _panel.ReloadSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isLoaded, "Settings 파일을 읽지 못함");

            InputField apiUrl = FindControlInRow<InputField>("apiUrl");
            Assert.IsNotNull(apiUrl, "apiUrl 글자 칸이 없음");
            Assert.AreEqual("http://old.example/log?msg=", apiUrl.text, "파일 값이 칸에 보이지 않음");

            apiUrl.onEndEdit.Invoke("  http://new.example/log?msg=  ");
            Assert.AreEqual("http://new.example/log?msg=", _panel.EditingSettings.apiUrl, "적은 주소가 앞뒤 공백을 지워 적용되지 않음");

            bool isSaved = await _panel.SaveSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isSaved, "저장하지 못함");

            Settings saved = JsonUtility.FromJson<Settings>(File.ReadAllText(_filePath));
            Assert.AreEqual("http://new.example/log?msg=", saved.apiUrl);
            Assert.AreEqual(90f, saved.resetTime, 0.001f, "바꾸지 않은 값이 그대로 남지 않음");
        });

        /// <summary>
        /// 읽는 중에 닫았다 다시 열면 앞의 읽기는 멈추고, 다시 연 읽기만 항목을 한 벌 만들어야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 읽는_중에_닫았다_다시_열면_항목을_한_벌만_만든다() => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_filePath, "{\"resetTime\":90}");

            _panel.Open();
            _panel.Close();
            _panel.Open();

            float deadline = Time.realtimeSinceStartup + 5f;
            while (_panel.EditingSettings == null && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Yield();
            }

            Assert.IsNotNull(_panel.EditingSettings, "다시 연 읽기가 끝나지 않음");
            Assert.IsTrue(FindButton("Save").interactable, "읽었는데 저장 버튼이 막혀 있음");

            // 지운 항목은 프레임 끝에 사라지므로 한 프레임 넘긴 뒤 셈.
            await UniTask.Yield();
            await UniTask.Delay(200, DelayType.Realtime);
            Assert.AreEqual(1, CountTexts("resetTime (s)"), "항목이 한 벌이 아님");
        });

        /// <summary>
        /// 프로젝트 항목의 getter가 예외를 던져도 오류만 남기고, 같은 탭의 뒤 항목은 다시 그려지며 패널을 열면 Settings.json 읽기도 그대로 끝나야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 프로젝트_getter가_예외를_던져도_설정_파일은_읽는다() => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_filePath, "{\"resetTime\":90}");
            bool isBroken = false;
            bool isAfterOn = false;
            _panel.SettingsTab.AddToggle("broken", () => isBroken ? throw new System.InvalidOperationException("broken getter") : false, _ => { });
            _panel.SettingsTab.AddToggle("after", () => isAfterOn, _ => { });

            // 프로젝트 항목은 Settings 탭의 Project 서브 탭에 있으므로, 그 서브 탭을 보던 채로 다시 열어 열 때 다시 그리게 함.
            _panel.Open();
            FindTabButton("SubTab", OptionsPanel.ProjectSubTabTitle).onClick.Invoke();
            _panel.Close();

            isBroken = true;
            isAfterOn = true;
            LogAssert.Expect(LogType.Exception, new Regex("broken getter"));
            _panel.Open();

            float deadline = Time.realtimeSinceStartup + 5f;
            while (_panel.EditingSettings == null && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Yield();
            }

            Assert.IsTrue(FindControlInRow<Toggle>("after").isOn, "예외를 던진 항목 뒤의 항목이 다시 그려지지 않음");
            Assert.IsNotNull(_panel.EditingSettings, "getter 예외 때문에 Settings.json을 읽지 않음");
            Assert.IsNotNull(FindControlInRow<Toggle>("alwaysOnTop"), "기본 항목이 만들어지지 않음");
        });

        /// <summary>
        /// 열려 있는 동안 패널 뒤 캔버스의 버튼은 레이캐스트 맨 위에 오지 않아야 함(어두운 배경이 클릭을 받음). 닫으면 다시 버튼이 맨 위여야 함.
        /// SystemCanvas처럼 높은 sortingOrder의 Overlay 캔버스(1920x1080 기준 CanvasScaler)에 패널을 두고, 낮은 캔버스에 화면 전체를 덮는 버튼을 둠.
        /// 화면 구석을 맞혀 창이 아니라 어두운 배경(Root)이 클릭을 받는지 확인함. CanvasScaler가 없으면 작은 화면에서 창이 구석까지 덮어 배경을 확인하지 못함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열려_있는_동안_뒤의_UI는_눌리지_않는다()
        {
            Assert.IsTrue(_canvas.TryGetComponent(out Canvas panelCanvas));
            panelCanvas.sortingOrder = 30000;
            CanvasScaler scaler = _canvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _canvas.AddComponent<GraphicRaycaster>();

            GameObject backCanvas = new GameObject("BackCanvas");
            GameObject eventSystem = new GameObject("TestEventSystem");
            try
            {
                Canvas back = backCanvas.AddComponent<Canvas>();
                back.renderMode = RenderMode.ScreenSpaceOverlay;
                back.sortingOrder = 100;
                backCanvas.AddComponent<GraphicRaycaster>();

                GameObject buttonObject = new GameObject("BackButton", typeof(RectTransform), typeof(Image), typeof(Button));
                RectTransform buttonRect = (RectTransform)buttonObject.transform;
                buttonRect.SetParent(backCanvas.transform, false);
                buttonRect.anchorMin = Vector2.zero;
                buttonRect.anchorMax = Vector2.one;
                buttonRect.offsetMin = Vector2.zero;
                buttonRect.offsetMax = Vector2.zero;

                EventSystem system = eventSystem.AddComponent<EventSystem>();
                yield return null;

                PointerEventData pointer = new PointerEventData(system) { position = new Vector2(2f, 2f) };
                List<RaycastResult> results = new List<RaycastResult>();

                system.RaycastAll(pointer, results);
                Assert.IsTrue(results.Count > 0 && results[0].gameObject == buttonObject, "닫힌 상태에서 뒤 버튼이 맨 위가 아님");

                _panel.Open();
                yield return null;
                results.Clear();
                system.RaycastAll(pointer, results);
                Assert.IsTrue(results.Count > 0, "열린 패널이 레이캐스트에 맞지 않음");
                Assert.IsTrue(results[0].gameObject.transform.IsChildOf(_panel.transform), "열려 있는데 뒤 UI가 맨 위로 맞음");
                Assert.AreEqual("Root", results[0].gameObject.name, "창 바깥에서 어두운 배경이 아닌 것이 맞음");

                _panel.Close();
                yield return null;
                results.Clear();
                system.RaycastAll(pointer, results);
                Assert.IsTrue(results.Count > 0 && results[0].gameObject == buttonObject, "닫았는데 뒤 버튼이 맨 위로 돌아오지 않음");
            }
            finally
            {
                Object.DestroyImmediate(backCanvas);
                Object.DestroyImmediate(eventSystem);
            }
        }

        /// <summary>
        /// 글꼴 주소는 읽기 전용 줄로 보이고, 빈 apiUrl은 빈 글자 칸으로 보이며, 저장해도 파일에 그대로 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 글꼴_주소는_읽기_전용으로_보이고_저장해도_남는다() => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_filePath, "{\"fonts\":[{\"key\":\"title\",\"address\":\"Fonts/Title.ttf\"}]}");

            bool isLoaded = await _panel.ReloadSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isLoaded, "Settings 파일을 읽지 못함");

            Assert.AreEqual(1, CountTexts("fonts[title]"), "폰트 줄이 없음");
            Assert.AreEqual(1, CountTexts("Fonts/Title.ttf"), "폰트 주소가 보이지 않음");
            InputField apiUrl = FindControlInRow<InputField>("apiUrl");
            Assert.IsNotNull(apiUrl, "apiUrl 칸이 없음");
            Assert.AreEqual(string.Empty, apiUrl.text, "빈 apiUrl이 빈 칸으로 보이지 않음");

            bool isSaved = await _panel.SaveSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isSaved, "저장하지 못함");

            Settings saved = JsonUtility.FromJson<Settings>(File.ReadAllText(_filePath));
            Assert.AreEqual("Fonts/Title.ttf", saved.fonts[0].address);
        });

        /// <summary>
        /// 앱이 끝나는 중에 열면 파일을 읽지 않고 저장을 막으며, 종료가 취소된 뒤 닫았다 다시 열면 읽고 저장할 수 있어야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 종료_중에는_저장을_막고_취소되면_다시_열_때_풀린다() => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_filePath, "{\"resetTime\":90}");

            try
            {
                QuitReason.Set("Test");
                _panel.Open();
                await UniTask.Delay(200, DelayType.Realtime);

                Assert.IsNull(_panel.EditingSettings, "종료 중인데 파일을 읽음");
                Assert.IsFalse(FindButton("Save").interactable, "종료 중인데 저장 버튼을 누를 수 있음");

                QuitReason.Clear();
                _panel.Close();
                _panel.Open();

                float deadline = Time.realtimeSinceStartup + 5f;
                while (_panel.EditingSettings == null && Time.realtimeSinceStartup < deadline)
                {
                    await UniTask.Yield();
                }

                Assert.IsNotNull(_panel.EditingSettings, "종료가 취소됐는데 파일을 읽지 않음");
                Assert.IsTrue(FindButton("Save").interactable, "종료가 취소됐는데 저장 버튼이 막혀 있음");
            }
            finally
            {
                QuitReason.Clear();
            }
        });

        /// <summary>
        /// 형식이 깨진 파일은 읽기에 실패하고, 저장 버튼이 막히며 저장해도 파일이 바뀌지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 읽기에_실패하면_파일을_덮어쓰지_않는다() => UniTask.ToCoroutine(async () =>
        {
            const string brokenJson = "{ \"resetTime\": 90, ";
            File.WriteAllText(_filePath, brokenJson);
            LogAssert.Expect(LogType.Error, new Regex("Failed to parse JSON"));

            bool isLoaded = await _panel.ReloadSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsFalse(isLoaded, "깨진 파일을 읽었다고 판단함");
            Assert.IsNull(_panel.EditingSettings);
            Assert.IsFalse(FindButton("Save").interactable, "읽기에 실패했는데 저장 버튼을 누를 수 있음");

            bool isSaved = await _panel.SaveSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsFalse(isSaved);
            Assert.AreEqual(brokenJson, File.ReadAllText(_filePath), "읽지 못한 파일을 덮어씀");
        });

        /// <summary>
        /// 프로젝트가 더한 증감 항목은 step의 배수로 바뀌고 범위를 넘지 않아야 함.
        /// </summary>
        [Test]
        public void 프로젝트_증감_항목은_step_배수로_범위_안에서_바뀐다()
        {
            float value = 0f;
            OptionsTab tab = _panel.AddTab("Project");
            tab.AddStepper("count", 0f, 10f, 2f, () => value, v => value = v);

            Button plus = FindButton("Plus");
            Button minus = FindButton("Minus");

            plus.onClick.Invoke();
            Assert.AreEqual(2f, value, 0.001f);

            minus.onClick.Invoke();
            minus.onClick.Invoke();
            Assert.AreEqual(0f, value, 0.001f, "최소값 아래로 내려감");

            value = 9.9f;
            plus.onClick.Invoke();
            Assert.AreEqual(10f, value, 0.001f, "최대값을 넘음");
        }

        /// <summary>
        /// 증감 항목의 숫자 칸에 직접 적으면 step의 배수가 아니어도 그 값이 되고, 범위를 넘으면 잘리며, 숫자가 아니면 바뀌지 않아야 함.
        /// 정수 항목은 정수로 맞추고, 버튼은 입력한 값에서 이어서 동작해야 함.
        /// </summary>
        [Test]
        public void 증감_항목은_숫자를_직접_입력할_수_있다()
        {
            float count = 10f;
            float speed = 1f;
            OptionsTab tab = _panel.AddTab("Project");
            tab.AddStepper("count", 0f, 100f, 5f, () => count, v => count = v);
            tab.AddStepper("speed", 0f, 2f, 0.5f, () => speed, v => speed = v);

            InputField countField = FindControlInRow<InputField>("count");
            InputField speedField = FindControlInRow<InputField>("speed");
            Assert.IsNotNull(countField, "숫자 입력 칸이 없음");
            Assert.AreEqual("10", countField.text);

            countField.onEndEdit.Invoke("93");
            Assert.AreEqual(93f, count, 0.001f, "입력한 값이 적용되지 않음");
            Assert.AreEqual("93", countField.text);

            countField.onEndEdit.Invoke("7.6");
            Assert.AreEqual(8f, count, 0.001f, "정수 항목이 정수로 맞춰지지 않음");

            countField.onEndEdit.Invoke("99999");
            Assert.AreEqual(100f, count, 0.001f, "최대값을 넘음");

            countField.onEndEdit.Invoke("-5");
            Assert.AreEqual(0f, count, 0.001f, "최소값 아래로 내려감");

            count = 42f;
            countField.onEndEdit.Invoke("");
            Assert.AreEqual(42f, count, 0.001f, "빈 입력이 값을 바꿈");
            Assert.AreEqual("42", countField.text, "빈 입력 뒤 지금 값으로 돌아오지 않음");

            countField.onEndEdit.Invoke("abc");
            Assert.AreEqual(42f, count, 0.001f, "숫자가 아닌 입력이 값을 바꿈");
            Assert.AreEqual("42", countField.text, "숫자가 아닌 입력 뒤 지금 값으로 돌아오지 않음");

            // 7.5는 "8"로 보임. 칸을 눌렀다 그대로 나가면("8") 값이 반올림되어 바뀌면 안 됨.
            count = 7.5f;
            tab.Refresh();
            Assert.AreEqual("8", countField.text);
            countField.onEndEdit.Invoke("8");
            Assert.AreEqual(7.5f, count, 0.001f, "보이던 글자 그대로인데 값이 바뀜");

            countField.onEndEdit.Invoke("93");
            FindButtonInRow("count", "Plus").onClick.Invoke();
            // 93 + 5 = 98은 step(5)의 배수가 아니므로 가까운 배수 100이 됨.
            Assert.AreEqual(100f, count, 0.001f, "입력한 값에서 버튼이 step 배수로 이어지지 않음");

            speedField.onEndEdit.Invoke("1,25");
            Assert.AreEqual(1.25f, speed, 0.001f, "소수 입력(쉼표)이 적용되지 않음");
            Assert.AreEqual("1.25", speedField.text);
        }

        /// <summary>
        /// 증감 항목은 보이는 자릿수만큼만 setter에 넘겨야 함. 입력 칸에 적은 값은 소수 둘째 자리(정수 간격은 정수)로 반올림하고,
        /// 버튼으로 0.1씩 더한 값에도 부동소수점 오차가 남지 않아야 함.
        /// </summary>
        [Test]
        public void 증감_항목은_보이는_자릿수로_반올림해_넘긴다()
        {
            float speed = 1f;
            float count = 0f;
            float ratio = 0f;
            OptionsTab tab = _panel.AddTab("Project");
            tab.AddStepper("speed", 0f, 5f, 0.05f, () => speed, v => speed = v);
            tab.AddStepper("count", 0f, 100f, 1f, () => count, v => count = v);
            tab.AddStepper("ratio", 0f, 1f, 0.1f, () => ratio, v => ratio = v);

            InputField speedField = FindControlInRow<InputField>("speed");
            speedField.onEndEdit.Invoke("1.357");
            Assert.AreEqual(1.36f, speed, "입력 값이 보이는 자릿수로 반올림되지 않음");
            Assert.AreEqual("1.36", speedField.text);

            FindControlInRow<InputField>("count").onEndEdit.Invoke("7.6");
            Assert.AreEqual(8f, count, "정수 간격 입력 값이 정수로 반올림되지 않음");

            Button plus = FindButtonInRow("ratio", "Plus");
            plus.onClick.Invoke();
            plus.onClick.Invoke();
            plus.onClick.Invoke();
            Assert.AreEqual(0.3f, ratio, "버튼으로 0.1을 세 번 더한 값이 0.3이 아님");

            // 0.1f × 9는 float로 0.90000004가 되므로, 반올림하지 않으면 여기서 어긋남.
            for (int i = 0; i < 6; i++) plus.onClick.Invoke();
            Assert.AreEqual(0.9f, ratio, "버튼으로 0.1을 아홉 번 더한 값에 오차가 남음");
        }

        /// <summary>
        /// 서브 탭 줄은 그 탭을 골랐을 때만 보이고, 고른 서브 탭의 페이지만 켜지며 그 항목을 getter로 다시 그려야 함.
        /// 탭에 직접 더한 항목은 서브 탭을 만든 뒤에 더해도 서브 탭 내용 위에 있어야 함.
        /// </summary>
        [Test]
        public void 서브_탭을_고르면_그_서브_탭_항목만_보인다()
        {
            bool isWide = false;
            bool isCommon = false;
            OptionsTab camera = _panel.AddTab("Camera");
            OptionsTab front = camera.AddSubTab("Front");
            OptionsTab rear = camera.AddSubTab("Rear");
            front.AddToggle("front flip", () => false, _ => { });
            rear.AddToggle("rear wide", () => isWide, _ => { });
            camera.AddToggle("common", () => isCommon, _ => { });

            // Settings 탭의 서브 탭 줄이 먼저 만들어지므로 Camera 탭 페이지 안과 그 서브 탭 줄을 찾음.
            GameObject strip = FindSubTabStrips()[1];
            Toggle frontFlip = FindControlInRow<Toggle>("front flip");
            Toggle rearWide = FindControlInRow<Toggle>("rear wide");
            Toggle common = FindControlInRow<Toggle>("common");

            _panel.Open();
            Assert.IsFalse(strip.activeSelf, "Settings 탭인데 다른 탭의 서브 탭 줄이 보임");

            FindTabButton("Tab", "Camera").onClick.Invoke();
            Assert.IsTrue(strip.activeInHierarchy, "탭을 골랐는데 서브 탭 줄이 보이지 않음");
            Assert.IsTrue(frontFlip.gameObject.activeInHierarchy, "첫 서브 탭이 먼저 보이지 않음");
            Assert.IsFalse(rearWide.gameObject.activeInHierarchy, "고르지 않은 서브 탭 항목이 보임");
            Assert.IsTrue(common.gameObject.activeInHierarchy, "탭에 직접 더한 항목이 보이지 않음");
            Assert.Less(common.transform.parent.parent.GetSiblingIndex(), FindChildIn(FindChild("Camera"), "SubPages").transform.GetSiblingIndex(),
                "탭에 직접 더한 항목이 서브 탭 내용 아래에 있음");

            isWide = true;
            isCommon = true;
            FindTabButton("SubTab", "Rear").onClick.Invoke();
            Assert.IsFalse(frontFlip.gameObject.activeInHierarchy, "다른 서브 탭을 골랐는데 앞 서브 탭 항목이 남음");
            Assert.IsTrue(rearWide.gameObject.activeInHierarchy, "고른 서브 탭 항목이 보이지 않음");
            Assert.IsTrue(rearWide.isOn, "서브 탭을 고를 때 항목을 다시 그리지 않음");
            Assert.IsTrue(common.isOn, "서브 탭을 고를 때 그 위의 탭 항목을 다시 그리지 않음");

            // 닫았다 열면 마지막에 보던 탭과 서브 탭이 그대로 보이고, 탭에 직접 더한 항목과 보던 서브 탭 항목을 다시 그려야 함.
            _panel.Close();
            isWide = false;
            isCommon = false;
            _panel.Open();
            Assert.IsTrue(rearWide.gameObject.activeInHierarchy, "다시 열었을 때 보던 서브 탭이 아님");
            Assert.IsFalse(common.isOn, "다시 열 때 탭에 직접 더한 항목을 다시 그리지 않음");
            Assert.IsFalse(rearWide.isOn, "다시 열 때 보던 서브 탭 항목을 다시 그리지 않음");

            // 이미 고른 탭에 나중에 서브 탭을 만들어도 서브 탭 줄이 바로 보여야 함.
            OptionsTab lights = _panel.AddTab("Lights");
            FindTabButton("Tab", "Lights").onClick.Invoke();
            lights.AddSubTab("Stage");
            GameObject lightsStrip = null;
            foreach (Transform child in _panel.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "SubTabs" && child.gameObject != strip) lightsStrip = child.gameObject;
            }

            Assert.IsNotNull(lightsStrip, "나중에 만든 서브 탭 줄이 없음");
            Assert.IsTrue(lightsStrip.activeInHierarchy, "고른 탭에 나중에 만든 서브 탭 줄이 보이지 않음");
            Assert.IsFalse(strip.activeInHierarchy, "다른 탭을 골랐는데 앞 탭의 서브 탭 줄이 남음");

            FindTabButton("Tab", OptionsPanel.SettingsTabTitle).onClick.Invoke();
            Assert.IsFalse(strip.activeSelf, "다른 탭으로 갔는데 서브 탭 줄이 남음");
        }

        /// <summary>
        /// Settings 탭과 서브 탭에는 서브 탭을 만들 수 없고, 이유를 알리는 예외를 던져야 함.
        /// </summary>
        [Test]
        public void Settings_탭과_서브_탭에는_서브_탭을_만들_수_없다()
        {
            OptionsTab sub = _panel.AddTab("Camera").AddSubTab("Front");

            Assert.Throws<System.InvalidOperationException>(() => _panel.SettingsTab.AddSubTab("Extra"));
            Assert.Throws<System.InvalidOperationException>(() => sub.AddSubTab("Nested"));
            Assert.Throws<System.ArgumentException>(() => _panel.AddTab("Other").AddSubTab(""));
        }

        /// <summary>
        /// 탭의 아래 줄 버튼은 그 탭을 골랐을 때만 보이고 닫기 버튼 바로 왼쪽에 있어야 하며, 누르면 넘긴 동작이 불려야 함.
        /// </summary>
        [Test]
        public void 탭의_아래_줄_버튼은_그_탭에서만_닫기_버튼_왼쪽에_보인다()
        {
            OptionsTab camera = _panel.AddTab("Camera");
            OptionsTab lights = _panel.AddTab("Lights");
            int clicked = 0;
            Button footer = _panel.AddFooterButton(camera, "Save camera", () => clicked++);
            Button close = FindButton("Close");

            Assert.AreEqual(close.transform.parent, footer.transform.parent, "아래 줄에 있지 않음");
            Assert.AreEqual(close.transform.GetSiblingIndex() - 1, footer.transform.GetSiblingIndex(), "닫기 버튼 바로 왼쪽이 아님");
            Assert.IsFalse(footer.gameObject.activeSelf, "Settings 탭인데 다른 탭의 아래 줄 버튼이 보임");

            FindTabButton("Tab", "Camera").onClick.Invoke();
            Assert.IsTrue(footer.gameObject.activeSelf, "그 탭을 골랐는데 아래 줄 버튼이 보이지 않음");
            Assert.IsFalse(FindButton("Save").gameObject.activeSelf, "Settings 탭의 저장 버튼이 함께 보임");
            footer.onClick.Invoke();
            Assert.AreEqual(1, clicked, "누른 동작이 불리지 않음");

            FindTabButton("Tab", "Lights").onClick.Invoke();
            Assert.IsFalse(footer.gameObject.activeSelf, "다른 탭으로 갔는데 아래 줄 버튼이 남음");

            // 이미 고른 탭에 나중에 더한 버튼도 바로 보여야 함.
            Button lightsFooter = _panel.AddFooterButton(lights, "Save lights", () => { });
            Assert.IsTrue(lightsFooter.gameObject.activeSelf, "고른 탭에 나중에 더한 아래 줄 버튼이 보이지 않음");
            Assert.AreEqual(close.transform.GetSiblingIndex() - 1, lightsFooter.transform.GetSiblingIndex(), "나중에 더한 버튼이 닫기 버튼 바로 왼쪽이 아님");
            Assert.IsFalse(footer.gameObject.activeSelf, "다른 탭의 아래 줄 버튼이 함께 보임");

            FindTabButton("Tab", OptionsPanel.SettingsTabTitle).onClick.Invoke();
            Assert.IsFalse(lightsFooter.gameObject.activeSelf, "Settings 탭으로 돌아왔는데 아래 줄 버튼이 남음");
            Assert.IsTrue(FindButton("Save").gameObject.activeSelf, "Settings 탭으로 돌아왔는데 저장 버튼이 보이지 않음");
        }

        /// <summary>
        /// Settings 탭과 서브 탭에는 아래 줄 버튼을 더할 수 없고, 한 탭에 두 번 더하거나 빈 이름·null 동작이면 예외를 던져야 함.
        /// </summary>
        [Test]
        public void 아래_줄_버튼은_AddTab으로_더한_탭에_하나만_더할_수_있다()
        {
            OptionsTab camera = _panel.AddTab("Camera");
            OptionsTab front = camera.AddSubTab("Front");

            Assert.Throws<System.ArgumentException>(() => _panel.AddFooterButton(_panel.SettingsTab, "Save", () => { }));
            Assert.Throws<System.ArgumentException>(() => _panel.AddFooterButton(front, "Save", () => { }));
            Assert.Throws<System.ArgumentException>(() => _panel.AddFooterButton(camera, "", () => { }));
            Assert.Throws<System.ArgumentNullException>(() => _panel.AddFooterButton(camera, "Save", null));
            Assert.Throws<System.ArgumentNullException>(() => _panel.AddFooterButton(null, "Save", () => { }));

            _panel.AddFooterButton(camera, "Save", () => { });
            Assert.Throws<System.InvalidOperationException>(() => _panel.AddFooterButton(camera, "Again", () => { }));
        }

        /// <summary>
        /// 탭이 줄 너비보다 많아도 탭 줄은 창 너비 그대로이고, 넘친 탭은 줄을 끝까지 넘기면 줄 안에 들어와야 함.
        /// 가로 스크롤바는 넘칠 때만 보여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 탭이_많아도_탭_줄은_창을_넘지_않고_좌우로_넘긴다()
        {
            Assert.IsTrue(FindChild("Tabs").TryGetComponent(out ScrollRect strip), "탭 줄이 좌우로 넘기는 영역이 아님");

            _panel.Open();
            yield return null;
            yield return null;
            Assert.IsFalse(strip.horizontalScrollbar.gameObject.activeSelf, "탭이 넘치지 않는데 스크롤바가 보임");

            for (int i = 0; i < 8; i++)
            {
                _panel.AddTab("Tab " + i);
            }

            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            Assert.IsTrue(strip.horizontalScrollbar.gameObject.activeSelf, "탭이 넘치는데 스크롤바가 보이지 않음");

            RectTransform viewport = strip.viewport;
            Assert.AreEqual(1100f - 48f, viewport.rect.width, 1f, "탭 줄 너비가 창 안쪽 너비와 다름");
            Assert.Greater(strip.content.rect.width, viewport.rect.width, "탭이 넘치는데 내용 너비가 줄 너비 이하임");

            RectTransform last = (RectTransform)FindTabButton("Tab", "Tab 7").transform;
            Assert.IsFalse(IsInsideHorizontally(viewport, last), "넘친 탭이 처음부터 줄 안에 있음");

            strip.horizontalNormalizedPosition = 1f;
            Canvas.ForceUpdateCanvases();
            Assert.IsTrue(IsInsideHorizontally(viewport, last), "끝까지 넘겨도 마지막 탭이 줄 안에 들어오지 않음");

            // 탭 버튼 위에서 휠을 아래로(scrollDelta.y 음수) 굴리면 이벤트가 줄까지 올라와 오른쪽(뒤쪽 탭)으로 넘어가야 함.
            strip.horizontalNormalizedPosition = 0f;
            Canvas.ForceUpdateCanvases();
            GameObject eventSystem = new GameObject("TestEventSystem");
            try
            {
                EventSystem system = eventSystem.AddComponent<EventSystem>();
                PointerEventData wheelDown = new PointerEventData(system) { scrollDelta = new Vector2(0f, -1f) };
                ExecuteEvents.ExecuteHierarchy(FindTabButton("Tab", "Tab 0").gameObject, wheelDown, ExecuteEvents.scrollHandler);
                // 좌표 변환 오차로 남는 아주 작은 값과 구분하도록 0보다 넉넉히 큰 기준을 씀.
                Assert.Greater(strip.horizontalNormalizedPosition, 0.01f, "휠을 아래로 굴렸는데 오른쪽으로 넘어가지 않음");
            }
            finally
            {
                Object.DestroyImmediate(eventSystem);
            }

            Assert.IsTrue(viewport.TryGetComponent(out Image viewportImage) && viewportImage.raycastTarget,
                "버튼 사이 틈에서 끌기·휠을 받을 배경이 없음");
        }

        /// <summary>
        /// 열면 숨어 있던 커서를 보이고, 닫으면 다시 숨겨야 함. 원래 보이던 커서는 닫아도 그대로 보여야 함.
        /// </summary>
        [Test]
        public void 열면_커서를_보이고_닫으면_원래대로_돌린다()
        {
            // 테스트 파일을 만들지 않음. 열면 시작하는 읽기가 끝나기 전에 닫으면 백그라운드 읽기가 파일을 잡고 있어 TearDown이 지우지 못함.
            // 파일이 없으면 읽기가 기다림 없이 경고만 남기고 끝남.
            Cursor.visible = false;
            _panel.Open();
            Assert.IsTrue(_panel.IsOpen);
            Assert.IsTrue(Cursor.visible, "열었는데 커서가 보이지 않음");

            _panel.Close();
            Assert.IsFalse(_panel.IsOpen);
            Assert.IsFalse(Cursor.visible, "닫았는데 커서가 남음");

            Cursor.visible = true;
            _panel.Open();
            _panel.Close();
            Assert.IsTrue(Cursor.visible, "원래 보이던 커서를 숨김");
        }

        /// <summary>
        /// 글자 입력 칸은 getter 값을 보이고, 입력을 끝낼 때 글자가 바뀌었을 때만 setter를 불러야 함(빈 글자도 값임).
        /// 여러 줄 칸은 Enter로 줄을 바꾸고 한 줄 칸보다 높아야 함.
        /// </summary>
        [Test]
        public void 글자_입력_항목은_끝낼_때_바뀐_글자만_적용한다()
        {
            string name = "front";
            string list = "a\nb";
            int setCount = 0;
            OptionsTab tab = _panel.AddTab("Project");
            tab.AddInput("name", () => name, value =>
            {
                name = value;
                setCount++;
            });
            tab.AddInput("list", () => list, value => list = value, 3);

            InputField nameField = FindControlInRow<InputField>("name");
            InputField listField = FindControlInRow<InputField>("list");
            Assert.IsNotNull(nameField, "글자 입력 칸이 없음");
            Assert.AreEqual("front", nameField.text);
            Assert.AreEqual(InputField.LineType.SingleLine, nameField.lineType);
            Assert.AreEqual(InputField.ContentType.Standard, nameField.contentType);

            nameField.onEndEdit.Invoke("rear camera");
            Assert.AreEqual("rear camera", name, "적은 글자가 적용되지 않음");
            Assert.AreEqual(1, setCount);

            nameField.onEndEdit.Invoke("rear camera");
            Assert.AreEqual(1, setCount, "글자가 그대로인데 setter를 부름");

            nameField.onEndEdit.Invoke(string.Empty);
            Assert.AreEqual(string.Empty, name, "빈 글자를 적용하지 않음");

            name = "changed outside";
            tab.Refresh();
            Assert.AreEqual("changed outside", nameField.text, "다시 그릴 때 getter 값을 보이지 않음");

            Assert.AreEqual(InputField.LineType.MultiLineNewline, listField.lineType, "여러 줄 칸이 Enter로 줄을 바꾸지 않음");
            Assert.AreEqual("a\nb", listField.text);
            listField.onEndEdit.Invoke("a\nb\nc");
            Assert.AreEqual("a\nb\nc", list);
            Assert.Greater(listField.GetComponent<LayoutElement>().preferredHeight, nameField.GetComponent<LayoutElement>().preferredHeight * 2f,
                "세 줄 칸이 한 줄 칸보다 충분히 높지 않음");

            Assert.Throws<System.ArgumentOutOfRangeException>(() => tab.AddInput("bad", () => string.Empty, _ => { }, 0));
        }

        /// <summary>
        /// 비밀 값 칸은 처음부터 ●로 가려 보이고, 눈 버튼을 누를 때만 보이며, 다른 탭을 고르거나 패널을 닫으면 다시 가려야 함.
        /// </summary>
        [Test]
        public void 비밀_입력_항목은_눈_버튼을_누를_때만_보이고_숨으면_다시_가린다()
        {
            string key = "test-key";
            OptionsTab tab = _panel.AddTab("Keys");
            tab.AddSecretInput("api key", () => key, value => key = value);

            InputField field = FindControlInRow<InputField>("api key");
            Button reveal = FindButtonInRow("api key", "Reveal");
            Assert.AreEqual(InputField.ContentType.Password, field.contentType, "처음부터 가려 보이지 않음");
            Assert.AreEqual('●', field.asteriskChar);
            Assert.AreEqual("test-key", field.text);
            // 화면에는 칸 너비에 들어가는 만큼만 그리므로 보이는 글자가 모두 ●인지만 봄
            StringAssert.IsMatch("^●+$", field.textComponent.text, "화면에 글자가 가려 보이지 않음");

            reveal.onClick.Invoke();
            Assert.AreEqual(InputField.ContentType.Standard, field.contentType, "눈 버튼을 눌렀는데 보이지 않음");
            StringAssert.StartsWith(field.textComponent.text, "test-key", "눈 버튼을 눌렀는데 화면 글자가 그대로 가려 있음");
            Assert.IsNotEmpty(field.textComponent.text);
            reveal.onClick.Invoke();
            Assert.AreEqual(InputField.ContentType.Password, field.contentType, "눈 버튼을 다시 눌렀는데 가리지 않음");
            StringAssert.IsMatch("^●+$", field.textComponent.text, "눈 버튼을 다시 눌렀는데 화면 글자가 보임");

            field.onEndEdit.Invoke("new-key");
            Assert.AreEqual("new-key", key, "적은 값이 적용되지 않음");

            _panel.Open();
            FindTabButton("Tab", "Keys").onClick.Invoke();
            reveal.onClick.Invoke();
            Assert.AreEqual(InputField.ContentType.Standard, field.contentType, "눈 버튼을 눌렀는데 보이지 않음");
            FindTabButton("Tab", OptionsPanel.SettingsTabTitle).onClick.Invoke();
            Assert.AreEqual(InputField.ContentType.Password, field.contentType, "다른 탭을 골랐는데 다시 가리지 않음");

            FindTabButton("Tab", "Keys").onClick.Invoke();
            reveal.onClick.Invoke();
            Assert.AreEqual(InputField.ContentType.Standard, field.contentType, "눈 버튼을 눌렀는데 보이지 않음");
            _panel.Close();
            Assert.AreEqual(InputField.ContentType.Password, field.contentType, "패널을 닫았는데 다시 가리지 않음");
        }

        /// <summary>
        /// 미리보기는 줄이 보이는 동안 매 프레임 그림을 받아 비율대로 보이고, 그림이 없으면 (no image)를 보이며,
        /// 보이기 시작할 때와 숨을 때 알리고 숨은 뒤에는 그림을 받지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 미리보기는_보이는_동안만_그림을_받아_비율대로_보인다()
        {
            Texture2D texture = new Texture2D(200, 100);
            try
            {
                Texture current = texture;
                int getCount = 0;
                List<bool> visibility = new List<bool>();
                OptionsTab tab = _panel.AddTab("Camera");
                RawImage image = tab.AddPreview("camera view", () =>
                {
                    getCount++;
                    return current;
                }, 300f, visibility.Add);
                Assert.AreSame(image, FindControlInRow<RawImage>("camera view"), "돌려준 RawImage가 미리보기 줄의 것이 아님");
                GameObject noImage = FindChild("NoImage");
                yield return null;
                Assert.AreEqual(0, getCount, "패널이 닫혀 숨어 있는데 그림을 받음");
                CollectionAssert.IsEmpty(visibility, "숨어 있는데 보인다고 알림");

                _panel.Open();
                FindTabButton("Tab", "Camera").onClick.Invoke();
                yield return null;
                CollectionAssert.AreEqual(new[] { true }, visibility, "보이기 시작할 때 알리지 않음");
                Assert.AreSame(texture, image.texture);
                Assert.IsTrue(image.gameObject.activeInHierarchy, "그림이 보이지 않음");
                Assert.IsFalse(noImage.activeSelf);
                Assert.AreEqual(2f, image.GetComponent<AspectRatioFitter>().aspectRatio, 0.001f, "그림 비율을 맞추지 않음");

                int countBefore = getCount;
                yield return null;
                Assert.Greater(getCount, countBefore, "보이는 동안 매 프레임 그림을 받지 않음");

                current = null;
                yield return null;
                Assert.IsFalse(image.gameObject.activeSelf, "그림이 없는데 RawImage가 보임");
                Assert.IsTrue(noImage.activeSelf, "그림이 없는데 (no image)가 보이지 않음");

                _panel.Close();
                CollectionAssert.AreEqual(new[] { true, false }, visibility, "숨을 때 알리지 않음");
                countBefore = getCount;
                yield return null;
                Assert.AreEqual(countBefore, getCount, "숨었는데 그림을 계속 받음");

                Assert.Throws<System.ArgumentOutOfRangeException>(() => tab.AddPreview("too small", () => null, 10f));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        /// 미리보기 getter가 예외를 던지면 매 프레임 쌓지 않고 한 번만 오류를 남기며 (no image)를 보여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 미리보기_getter가_예외를_던지면_한_번만_남긴다()
        {
            LogAssert.Expect(LogType.Exception, new Regex("no camera"));
            OptionsTab tab = _panel.AddTab("Camera");
            RawImage image = tab.AddPreview(string.Empty, () => throw new System.InvalidOperationException("no camera"), 200f);

            _panel.Open();
            FindTabButton("Tab", "Camera").onClick.Invoke();
            yield return null;
            yield return null;

            Assert.IsFalse(image.gameObject.activeSelf, "그림을 받지 못했는데 RawImage가 보임");
            Assert.IsTrue(FindChild("NoImage").activeSelf, "그림을 받지 못했는데 (no image)가 보이지 않음");
            // 두 번째 예외 로그는 Expect하지 않았으므로 남으면 테스트가 실패함(파일 없음 경고는 상관없음).
        }

        /// <summary>
        /// 글자 입력 칸에 포커스가 있는 동안만 TextInputFocus.IsTyping이 true여야 함(한 글자 단축키를 막는 데 씀).
        /// </summary>
        [UnityTest]
        public IEnumerator 글자_입력_칸에_적는_동안만_적는_중으로_본다()
        {
            GameObject eventSystem = new GameObject("TestEventSystem");
            try
            {
                EventSystem system = eventSystem.AddComponent<EventSystem>();
                string name = "front";
                OptionsTab tab = _panel.AddTab("Project");
                tab.AddInput("name", () => name, value => name = value);
                InputField field = FindControlInRow<InputField>("name");

                _panel.Open();
                FindTabButton("Tab", "Project").onClick.Invoke();
                Assert.IsFalse(TextInputFocus.IsTyping, "고른 칸이 없는데 적는 중으로 봄");

                system.SetSelectedGameObject(field.gameObject);
                yield return null;
                Assert.IsTrue(field.isFocused, "칸을 골랐는데 포커스가 없음");
                Assert.IsTrue(TextInputFocus.IsTyping, "칸에 적는 중인데 적는 중으로 보지 않음");

                // Enter로 끝낸 직후처럼 칸이 선택된 채 남아도 적는 중이 아니면 단축키를 막지 않아야 함
                field.DeactivateInputField();
                Assert.AreSame(field.gameObject, system.currentSelectedGameObject);
                Assert.IsFalse(TextInputFocus.IsTyping, "적기를 끝냈는데 적는 중으로 봄");

                system.SetSelectedGameObject(null);
                yield return null;
                Assert.IsFalse(TextInputFocus.IsTyping, "칸에서 나왔는데 적는 중으로 봄");
            }
            finally
            {
                Object.DestroyImmediate(eventSystem);
            }
        }

        /// <summary>
        /// 버튼 콜백이 같은 탭의 다른 값을 바꾼 뒤 Refresh를 부르면 패널을 닫지 않고도 바뀐 값이 보이고,
        /// Settings 탭에서 고치고 저장하지 않은 값은 그대로 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 콜백이_바꾼_값을_Refresh로_다시_그린다() => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_filePath, "{\"alwaysOnTop\":true}");
            bool isLoaded = await _panel.ReloadSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isLoaded, "Settings 파일을 읽지 못함");

            string status = "waiting";
            bool isEnabled = false;
            int statusReadCount = 0;
            OptionsTab tab = _panel.AddTab("Project");
            OptionsTab sub = tab.AddSubTab("Sub");
            tab.AddText("status", () =>
            {
                statusReadCount++;
                return status;
            });
            _panel.SettingsTab.AddText("status in settings", () => status + " in settings");
            sub.AddToggle("enabled", () => isEnabled, value => isEnabled = value);
            tab.AddButton("Run", () =>
            {
                status = "done";
                isEnabled = true;
                tab.Refresh();
            });

            FindControlInRow<Toggle>("alwaysOnTop").isOn = false;
            // Settings 탭 Sound 서브 탭의 시험음 버튼도 이름이 Button이라 글자로 찾음.
            FindTabButton("Button", "Run").onClick.Invoke();

            Assert.AreEqual(1, CountTexts("done"), "콜백이 바꾼 글자가 다시 그려지지 않음");
            Assert.IsTrue(FindControlInRow<Toggle>("enabled").isOn, "보이는 서브 탭의 항목이 다시 그려지지 않음");

            _panel.SettingsTab.Refresh();
            Assert.AreEqual(1, CountTexts("done in settings"), "Settings 탭에 더한 프로젝트 항목이 다시 그려지지 않음");
            Assert.IsFalse(_panel.EditingSettings.alwaysOnTop, "저장 안 한 Settings 값이 사라짐");
            Assert.IsFalse(FindControlInRow<Toggle>("alwaysOnTop").isOn, "저장 안 한 Settings 값이 화면에서 되돌아감");

            Object.DestroyImmediate(_canvas);
            statusReadCount = 0;
            tab.Refresh();
            Assert.AreEqual(0, statusReadCount, "패널이 파괴됐는데 항목을 다시 그림");
        });

        /// <summary>
        /// 슬라이더 setter가 값을 다듬고 Refresh를 부르면 끌던 값이 아니라 다듬은 값이 글자로 보여야 함.
        /// </summary>
        [Test]
        public void 슬라이더_setter가_다듬은_값을_글자로_보인다()
        {
            float volume = 0f;
            OptionsTab tab = _panel.AddTab("Project");
            tab.AddSlider("volume", 0f, 1f, () => volume, value =>
            {
                volume = Mathf.Round(value * 10f) / 10f;
                tab.Refresh();
            });

            Slider slider = FindControlInRow<Slider>("volume");
            slider.value = 0.53f;

            Assert.AreEqual(0.5f, slider.value, 0.001f);
            Assert.AreEqual(1, CountTexts("0.50"), "글자가 다듬은 값이 아님");
        }

        /// <summary>
        /// 슬라이더는 끌던 값을 그대로 넘기지 않고, 보이는 소수 둘째 자리로 반올림해 setter에 넘겨야 함.
        /// </summary>
        [Test]
        public void 슬라이더는_소수_둘째_자리로_반올림해_넘긴다()
        {
            float volume = 0f;
            OptionsTab tab = _panel.AddTab("Project");
            tab.AddSlider("volume", 0f, 1f, () => volume, value => volume = value);

            Slider slider = FindControlInRow<Slider>("volume");
            slider.value = 0.734561f;

            Assert.AreEqual(0.73f, volume, "setter가 끌던 값을 그대로 받음");
            Assert.AreEqual(1, CountTexts("0.73"), "보이는 글자가 넘긴 값과 다름");
        }

        /// <summary>
        /// 열림 알림 안에서 Close를 부르면 패널이 열리지 않고, 다음에 정상으로 열고 닫을 수 있어야 함.
        /// 예전 순서로는 화면은 켜지고 닫힌 상태로 남아 닫기 버튼이 듣지 않았음.
        /// </summary>
        [Test]
        public void 열림_알림에서_닫으면_패널이_열리지_않는다()
        {
            bool isAllowed = false;
            OptionsTab tab = _panel.AddTab("Project");
            tab.AddText("status", () => "shown");
            GameObject strip = FindChild("Tabs");
            using System.IDisposable subscription = _panel.OpenChanged.Subscribe(isOpen =>
            {
                if (isOpen && !isAllowed) _panel.Close();
            });

            Cursor.visible = false;
            _panel.Open();
            Assert.IsFalse(_panel.IsOpen);
            Assert.IsFalse(strip.activeInHierarchy, "닫았는데 화면이 보임");
            Assert.IsFalse(Cursor.visible, "열리지 않았는데 커서가 보임");

            isAllowed = true;
            _panel.Open();
            Assert.IsTrue(strip.activeInHierarchy, "다음에 열리지 않음");
            _panel.Close();
            Assert.IsFalse(strip.activeInHierarchy, "다음에 닫히지 않음");
        }

        /// <summary>
        /// 칸을 누르기만 하고 적지 않은 사이 값이 밖에서 바뀌면, 칸에서 나올 때 보이던 옛 값으로 되돌리지 않고 새 값을 보여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 누르기만_한_칸은_밖에서_바뀐_값을_되돌리지_않는다()
        {
            GameObject eventSystem = new GameObject("TestEventSystem");
            try
            {
                EventSystem system = eventSystem.AddComponent<EventSystem>();
                string name = "old";
                float count = 5f;
                OptionsTab tab = _panel.AddTab("Project");
                tab.AddInput("name", () => name, value => name = value);
                tab.AddStepper("count", 0f, 100f, 1f, () => count, value => count = value);
                InputField nameField = FindControlInRow<InputField>("name");
                InputField countField = FindControlInRow<InputField>("count");
                _panel.Open();
                FindTabButton("Tab", "Project").onClick.Invoke();

                system.SetSelectedGameObject(countField.gameObject);
                yield return null;
                Assert.IsTrue(countField.isFocused, "숫자 칸에 포커스가 없음");
                count = 10f;
                tab.Refresh();

                system.SetSelectedGameObject(nameField.gameObject);
                yield return null;
                Assert.AreEqual(10f, count, 0.001f, "누르기만 한 숫자 칸이 값을 되돌림");
                Assert.AreEqual("10", countField.text, "칸에서 나온 뒤 새 값을 보이지 않음");
                Assert.IsTrue(nameField.isFocused, "글자 칸에 포커스가 없음");
                name = "new";
                tab.Refresh();

                system.SetSelectedGameObject(null);
                yield return null;
                Assert.AreEqual("new", name, "누르기만 한 글자 칸이 값을 되돌림");
                Assert.AreEqual("new", nameField.text, "칸에서 나온 뒤 새 값을 보이지 않음");
            }
            finally
            {
                Object.DestroyImmediate(eventSystem);
            }
        }

        /// <summary>
        /// 열림은 항목을 그리기 전에, 닫힘은 적던 글자가 적용된 뒤에 알려야 함. 그래야 열 때 새로 읽은 값이 바로 보이고,
        /// 닫을 때 버린 값이 적던 글자로 다시 덮이지 않음. 적는 동안의 Refresh는 숫자 칸과 글자 칸을 덮지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열림은_그리기_전에_닫힘은_적던_글자를_적용한_뒤에_알린다()
        {
            GameObject eventSystem = new GameObject("TestEventSystem");
            try
            {
                EventSystem system = eventSystem.AddComponent<EventSystem>();
                string name = "old";
                float count = 1f;
                List<string> events = new List<string>();
                OptionsTab tab = _panel.AddTab("Project");
                tab.AddInput("name", () => name, value =>
                {
                    name = value;
                    events.Add("set " + value);
                });
                tab.AddStepper("count", 0f, 100f, 1f, () => count, value => count = value);
                tab.AddPreview("view", () => null, 100f, isVisible => events.Add(isVisible ? "shown" : "hidden"));
                InputField nameField = FindControlInRow<InputField>("name");
                InputField countField = FindControlInRow<InputField>("count");

                _panel.Open();
                FindTabButton("Tab", "Project").onClick.Invoke();
                _panel.Close();
                events.Clear();

                // 프로젝트 탭이 열 때 저장된 값을 읽고 닫을 때 저장 안 한 값을 버리는 사용법
                using System.IDisposable subscription = _panel.OpenChanged.Subscribe(isOpen =>
                {
                    name = "saved";
                    events.Add(isOpen ? "open" : "close");
                });

                _panel.Open();
                Assert.AreEqual("saved", nameField.text, "열림 알림에서 바꾼 값이 처음부터 보이지 않음");

                system.SetSelectedGameObject(countField.gameObject);
                yield return null;
                Assert.IsTrue(countField.isFocused, "숫자 칸에 포커스가 없음");
                countField.text = "42";
                tab.Refresh();
                Assert.AreEqual("42", countField.text, "적던 숫자를 덮음");

                system.SetSelectedGameObject(nameField.gameObject);
                yield return null;
                Assert.AreEqual(42f, count, 0.001f, "숫자 칸에서 나왔는데 적용되지 않음");
                Assert.IsTrue(nameField.isFocused, "글자 칸에 포커스가 없음");
                nameField.text = "typing";
                tab.Refresh();
                Assert.AreEqual("typing", nameField.text, "적던 글자를 덮음");

                _panel.Close();
                CollectionAssert.AreEqual(new[] { "open", "shown", "set typing", "hidden", "close" }, events, "알림 순서가 틀림");
                Assert.AreEqual("saved", name, "닫을 때 버린 값이 적던 글자로 다시 덮임");
            }
            finally
            {
                Object.DestroyImmediate(eventSystem);
            }
        }

        /// <summary>
        /// Settings 탭의 Settings.json 항목은 역할별 서브 탭에 나뉘어 고른 서브 탭의 항목만 보여야 함.
        /// 프로젝트 항목을 담는 Project 서브 탭은 항목이 생겨야 버튼이 보이고, 그 항목은 Project 서브 탭에서 보여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator Settings_탭은_역할별_서브_탭으로_나뉜다() => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_filePath, "{\"alwaysOnTop\":true,\"apiUrl\":\"http://log.example/\"}");
            // 열면 패널이 파일을 새로 읽으므로 그 읽기가 끝나기를 기다림.
            _panel.Open();
            await UniTask.WaitUntil(() => _panel.EditingSettings != null).AwaitWithRealtimeTimeout(3f, "열 때 Settings 파일을 읽지 못함");

            GameObject settingsStrip = FindSubTabStrips()[0];
            Assert.IsTrue(settingsStrip.activeInHierarchy, "Settings 탭인데 서브 탭 줄이 보이지 않음");
            Toggle useInactivityTimer = FindControlInRow<Toggle>("useInactivityTimer");
            Toggle alwaysOnTop = FindControlInRow<Toggle>("alwaysOnTop");
            Assert.IsTrue(useInactivityTimer.gameObject.activeInHierarchy, "첫 서브 탭(General) 항목이 보이지 않음");
            Assert.IsFalse(alwaysOnTop.gameObject.activeInHierarchy, "고르지 않은 Window 서브 탭 항목이 보임");

            FindTabButton("SubTab", "Window").onClick.Invoke();
            Assert.IsTrue(alwaysOnTop.gameObject.activeInHierarchy, "Window 서브 탭을 골랐는데 항목이 보이지 않음");
            Assert.IsTrue(alwaysOnTop.isOn, "Window 서브 탭 항목에 파일 값이 보이지 않음");
            Assert.IsFalse(useInactivityTimer.gameObject.activeInHierarchy, "다른 서브 탭을 골랐는데 General 항목이 남음");
            Assert.IsNotNull(FindControlInRow<InputField>("apiUrl"), "Server 서브 탭에 apiUrl이 없음");
            Assert.IsNotNull(FindControlInRow<Slider>("masterVolume"), "Sound 서브 탭에 masterVolume이 없음");

            Button projectButton = FindTabButton("SubTab", OptionsPanel.ProjectSubTabTitle);
            Assert.IsFalse(projectButton.gameObject.activeSelf, "프로젝트 항목이 없는데 Project 서브 탭이 보임");

            bool isProjectOn = true;
            _panel.SettingsTab.AddToggle("project option", () => isProjectOn, value => isProjectOn = value);
            _panel.Close();
            _panel.Open();
            Assert.IsTrue(projectButton.gameObject.activeSelf, "프로젝트 항목을 더했는데 Project 서브 탭이 보이지 않음");

            Toggle projectOption = FindControlInRow<Toggle>("project option");
            Assert.IsFalse(projectOption.gameObject.activeInHierarchy, "프로젝트 항목이 Project 서브 탭 밖에 보임");
            projectButton.onClick.Invoke();
            Assert.IsTrue(projectOption.gameObject.activeInHierarchy, "Project 서브 탭을 골랐는데 프로젝트 항목이 보이지 않음");
            Assert.IsTrue(projectOption.isOn);
        });

        /// <summary>
        /// Sound 서브 탭은 전체 볼륨과 카테고리(빠진 BGM 포함)마다 볼륨·출력 장치를 보이고, 바꾼 값이 저장한 파일에 남아야 함.
        /// 저장한 장치가 연결돼 있지 않으면 (not connected)로 보이고, 다른 장치를 골랐다가 다시 고르면 저장한 장치 값으로 돌아와야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator Sound_서브_탭에서_전체와_카테고리_볼륨과_장치를_고른다() => UniTask.ToCoroutine(async () =>
        {
            const string missingId = "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}";
            File.WriteAllText(_filePath,
                "{\"masterVolume\":0.5,\"soundCategories\":[{\"name\":\"SFX\",\"volume\":0.4,\"deviceId\":\"" + missingId +
                "\",\"deviceName\":\"Gone Speaker\"}],\"sounds\":[{\"key\":\"click\",\"clipPath\":\"Sounds/click.wav\",\"volume\":0.7}]}");
            bool isLoaded = await _panel.ReloadSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isLoaded, "Settings 파일을 읽지 못함");

            Assert.AreEqual(0.5f, FindControlInRow<Slider>("masterVolume").value, 0.001f, "전체 볼륨 파일 값이 보이지 않음");
            Assert.AreEqual(1f, FindControlInRow<Slider>("soundCategories[BGM].volume").value, 0.001f, "빠진 BGM 카테고리를 보이지 않음");
            Assert.AreEqual(1f, FindControlInRow<Slider>("soundCategories[Video].volume").value, 0.001f, "빠진 Video 카테고리를 보이지 않음");
            Assert.AreEqual(0.4f, FindControlInRow<Slider>("soundCategories[SFX].volume").value, 0.001f, "카테고리 볼륨 파일 값이 보이지 않음");
            Assert.AreEqual("Default device", FindChoiceText("soundCategories[BGM].device").text);
            Text sfxDevice = FindChoiceText("soundCategories[SFX].device");
            Assert.AreEqual("Gone Speaker (not connected)", sfxDevice.text, "연결 안 된 저장 장치를 알리지 않음");

            // 연결 안 된 장치는 목록 맨 끝이므로 > 를 누르면 처음(기본 장치)으로 돌아감.
            FindButtonInRow("soundCategories[SFX].device", "Next").onClick.Invoke();
            Assert.AreEqual("Default device", sfxDevice.text);
            SoundCategorySetting sfx = _panel.EditingSettings.soundCategories[1];
            Assert.AreEqual("SFX", sfx.name);
            Assert.IsFalse(sfx.HasDevice, "기본 장치를 골랐는데 장치 값이 남음");

            FindButtonInRow("soundCategories[SFX].device", "Previous").onClick.Invoke();
            Assert.AreEqual("Gone Speaker (not connected)", sfxDevice.text);
            Assert.AreEqual(missingId, sfx.deviceId, "저장한 장치를 다시 골랐는데 ID가 돌아오지 않음");

            FindControlInRow<Slider>("masterVolume").value = 0.8f;
            FindControlInRow<Slider>("soundCategories[BGM].volume").value = 0.6f;

            bool isSaved = await _panel.SaveSettingsFileAsync(default).AwaitWithRealtimeTimeout();
            Assert.IsTrue(isSaved, "저장하지 못함");

            Settings saved = JsonUtility.FromJson<Settings>(File.ReadAllText(_filePath));
            Assert.AreEqual(0.8f, saved.masterVolume, 0.001f);
            Assert.AreEqual(3, saved.soundCategories.Length);
            Assert.AreEqual("BGM", saved.soundCategories[0].name);
            Assert.AreEqual("Video", saved.soundCategories[2].name);
            Assert.AreEqual(0.6f, saved.soundCategories[0].volume, 0.001f);
            Assert.AreEqual(0.4f, saved.soundCategories[1].volume, 0.001f);
            Assert.AreEqual(missingId, saved.soundCategories[1].deviceId);
            Assert.AreEqual("Gone Speaker", saved.soundCategories[1].deviceName);
            Assert.AreEqual(0.7f, saved.sounds[0].volume, 0.001f);
        });

        /// <summary>
        /// 고르는 항목은 &lt; &gt; 버튼으로 앞뒤 항목을 고르고 끝에서 반대쪽 끝으로 돌아가야 함. 범위 밖 값은 (none)으로 보이고,
        /// 만든 뒤 목록을 바꿔도 항목은 바뀌지 않아야 함.
        /// </summary>
        [Test]
        public void 고르는_항목은_앞뒤로_넘기고_끝에서_돌아간다()
        {
            int index = 5;
            List<string> options = new List<string> { "A", "B", "C" };
            OptionsTab tab = _panel.AddTab("Choice");
            tab.AddChoice("mode", options, () => index, value => index = value);
            options[0] = "changed";

            Text valueText = FindChoiceText("mode");
            Assert.AreEqual("(none)", valueText.text, "범위 밖 값을 (none)으로 보이지 않음");

            Button next = FindButtonInRow("mode", "Next");
            Button previous = FindButtonInRow("mode", "Previous");
            next.onClick.Invoke();
            Assert.AreEqual(0, index, "범위 밖에서 > 는 첫 항목을 골라야 함");
            Assert.AreEqual("A", valueText.text, "만든 뒤 바꾼 목록이 보임");

            previous.onClick.Invoke();
            Assert.AreEqual(2, index, "첫 항목에서 < 는 마지막 항목으로 돌아가야 함");
            next.onClick.Invoke();
            Assert.AreEqual(0, index, "마지막 항목에서 > 는 첫 항목으로 돌아가야 함");
            next.onClick.Invoke();
            Assert.AreEqual("B", valueText.text);

            Assert.Throws<System.ArgumentException>(() => tab.AddChoice("empty", new string[0], () => 0, _ => { }));
            Assert.Throws<System.ArgumentNullException>(() => tab.AddChoice("null", null, () => 0, _ => { }));
        }

        /// <summary>
        /// 항목 이름 글자가 label인 줄에서 T 컴포넌트를 찾음. 꺼진 탭 페이지도 찾도록 비활성 오브젝트를 포함함.
        /// </summary>
        private T FindControlInRow<T>(string label) where T : Component
        {
            foreach (Text text in _panel.GetComponentsInChildren<Text>(true))
            {
                if (text.text != label) continue;

                T control = text.transform.parent.GetComponentInChildren<T>(true);
                if (control) return control;
            }

            return null;
        }

        /// <summary>
        /// 항목 이름 글자가 label인 줄에서 이름이 name인 버튼을 찾음.
        /// </summary>
        private Button FindButtonInRow(string label, string name)
        {
            foreach (Text text in _panel.GetComponentsInChildren<Text>(true))
            {
                if (text.text != label) continue;

                foreach (Button button in text.transform.parent.GetComponentsInChildren<Button>(true))
                {
                    if (button.name == name) return button;
                }
            }

            Assert.Fail(label + " 줄에 " + name + " 버튼이 없음");
            return null;
        }

        /// <summary>
        /// 글자가 text인 Text 수를 셈. 비활성 오브젝트를 포함함.
        /// </summary>
        private int CountTexts(string text)
        {
            int count = 0;
            foreach (Text label in _panel.GetComponentsInChildren<Text>(true))
            {
                if (label.text == text) count++;
            }

            return count;
        }

        /// <summary>
        /// 이름이 name인 버튼을 찾음. 비활성 오브젝트를 포함함.
        /// </summary>
        private Button FindButton(string name)
        {
            foreach (Button button in _panel.GetComponentsInChildren<Button>(true))
            {
                if (button.name == name) return button;
            }

            Assert.Fail(name + " 버튼이 없음");
            return null;
        }

        /// <summary>
        /// 이름이 name이고 글자가 label인 탭(서브 탭) 버튼을 찾음. 비활성 오브젝트를 포함함.
        /// </summary>
        private Button FindTabButton(string name, string label)
        {
            foreach (Button button in _panel.GetComponentsInChildren<Button>(true))
            {
                if (button.name != name) continue;

                Text text = button.GetComponentInChildren<Text>(true);
                if (text && text.text == label) return button;
            }

            Assert.Fail(label + " 글자의 " + name + " 버튼이 없음");
            return null;
        }

        /// <summary>
        /// 서브 탭 줄을 만든 순서대로 모음. 첫째는 Settings 탭의 줄임. 비활성 오브젝트를 포함함.
        /// </summary>
        private List<GameObject> FindSubTabStrips()
        {
            List<GameObject> strips = new List<GameObject>();
            foreach (Transform child in _panel.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "SubTabs") strips.Add(child.gameObject);
            }

            return strips;
        }

        /// <summary>
        /// parent 아래에서 이름이 name인 오브젝트를 찾음. 비활성 오브젝트를 포함함.
        /// </summary>
        private static GameObject FindChildIn(GameObject parent, string name)
        {
            foreach (Transform child in parent.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == name) return child.gameObject;
            }

            Assert.Fail(parent.name + " 아래에 " + name + " 오브젝트가 없음");
            return null;
        }

        /// <summary>
        /// 고르는 항목(AddChoice)에서 항목 이름이 label인 줄의 고른 값 글자를 찾음.
        /// </summary>
        private Text FindChoiceText(string label)
        {
            foreach (Text text in _panel.GetComponentsInChildren<Text>(true))
            {
                if (text.text != label) continue;

                Transform value = text.transform.parent.Find("Value/Text");
                if (value && value.TryGetComponent(out Text valueText)) return valueText;
            }

            Assert.Fail(label + " 고르는 항목이 없음");
            return null;
        }

        /// <summary>
        /// 이름이 name인 패널 아래 오브젝트를 찾음. 비활성 오브젝트를 포함함.
        /// </summary>
        private GameObject FindChild(string name)
        {
            foreach (Transform child in _panel.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == name) return child.gameObject;
            }

            Assert.Fail(name + " 오브젝트가 없음");
            return null;
        }

        /// <summary>
        /// target의 좌우 끝이 area의 좌우 끝 안에 있는지 월드 좌표로 확인함.
        /// </summary>
        private static bool IsInsideHorizontally(RectTransform area, RectTransform target)
        {
            Vector3[] areaCorners = new Vector3[4];
            Vector3[] targetCorners = new Vector3[4];
            area.GetWorldCorners(areaCorners);
            target.GetWorldCorners(targetCorners);
            return targetCorners[0].x >= areaCorners[0].x - 0.5f && targetCorners[2].x <= areaCorners[2].x + 0.5f;
        }

        /// <summary>
        /// 테스트 파일과 저장이 남겼을 수 있는 임시 파일을 지움.
        /// </summary>
        private void DeleteTestFile()
        {
            if (File.Exists(_filePath)) File.Delete(_filePath);

            string tempPath = _filePath + JsonLoader.TempFileSuffix;
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
