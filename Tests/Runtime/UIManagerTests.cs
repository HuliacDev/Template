using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using HuliacDev.Data;
using HuliacDev.UI;
using HuliacDev.Utils;
using HuliacDev.Video;

namespace HuliacDev.Tests
{
    /// <summary>
    /// UIManager의 폰트 대기열 및 UI 설정 적용 검증.
    ///
    /// 설정 로드는 비동기이므로, 로드가 끝나기 전에 SetText/SetButton이 호출되는 레이스가
    /// 실제로 발생한다. 이때 폰트 키를 성급히 거부하면 이후 폰트가 로드되어도 적용 대상을
    /// 찾지 못해 폰트가 영구히 누락된다(be022c0에서 수정).
    /// </summary>
    public class UIManagerTests
    {
        private GameObject _managerGo;
        private UIManager _uiManager;
        private readonly List<GameObject> _spawned = new List<GameObject>();

        private static readonly BindingFlags Nonpublic = BindingFlags.NonPublic | BindingFlags.Instance;

        [SetUp]
        public void SetUp()
        {
            // 소비 프로젝트의 루트 스코프가 띄운 매니저가 남아 있으면 여기서 만든 인스턴스가 중복으로 파괴되므로 가드를 비움.
            SingletonGuard<UIManager>.ResetForTesting();
            SingletonGuard<SoundManager>.ResetForTesting();

            // Awake만 돌고 Start(설정 로드)는 아직 실행되지 않은 상태를 사용함.
            _managerGo = new GameObject("UIManagerTests");
            _uiManager = _managerGo.AddComponent<UIManager>();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _spawned)
            {
                if (go) UnityEngine.Object.DestroyImmediate(go);
            }
            _spawned.Clear();

            if (_managerGo) UnityEngine.Object.DestroyImmediate(_managerGo);
        }

        /// <summary>
        /// 설정 로드 전에는 키 유효성을 판단할 수 없으므로 무조건 대기열에 넣어야 함.
        /// 여기서 거부하면 폰트가 영구히 적용되지 않는다.
        /// </summary>
        [Test]
        public void 설정_로드_전에_요청된_폰트는_대기열에_보관된다()
        {
            Assert.IsFalse(GetIsSettingsLoaded(), "설정이 아직 로드되지 않은 상태여야 함");

            SetText("Label", "body");

            Assert.AreEqual(1, GetPendingKeyCount(),
                "설정 로드 전 요청이 대기열에 들어가지 않으면 폰트가 영구히 누락됨");
        }

        /// <summary>
        /// 설정 로드 시점에 유효성을 판정하여, 실제로 존재하지 않는 키만 정리해야 함.
        /// </summary>
        [Test]
        public void 설정_로드_후_알_수_없는_폰트키만_대기열에서_제거된다()
        {
            SetText("Valid", "body");
            SetText("Invalid", "없는키");
            Assert.AreEqual(2, GetPendingKeyCount(), "로드 전에는 둘 다 보관되어야 함");

            SimulateSettingsLoaded("body", "Fonts/Sample");

            Assert.AreEqual(1, GetPendingKeyCount(), "유효한 키만 남아야 함");
            Assert.IsTrue(GetPendingKeys().Contains("body"));
        }

        /// <summary>
        /// 설정 로드가 끝난 뒤에는 알 수 없는 키를 즉시 거부해야 함.
        /// </summary>
        [Test]
        public void 설정_로드_후_알_수_없는_폰트키는_즉시_거부된다()
        {
            SimulateSettingsLoaded("body", "Fonts/Sample");

            SetText("AfterLoad", "또다른없는키");

            Assert.AreEqual(0, GetPendingKeyCount(), "로드 후 무효 키는 대기열에 쌓이지 않아야 함");
        }

        /// <summary>
        /// 폰트 외 텍스트 속성은 설정 로드 여부와 무관하게 즉시 적용되어야 함.
        /// </summary>
        [Test]
        public void 텍스트_속성은_설정_로드와_무관하게_즉시_적용된다()
        {
            GameObject go = SetText("Styled", null, "안녕하세요", 33, TextAnchor.LowerRight);

            Assert.IsTrue(go.TryGetComponent(out Text text), "SetText가 Text를 붙여야 함");
            Assert.AreEqual("안녕하세요", text.text);
            Assert.AreEqual(33, text.fontSize);
            Assert.AreEqual(TextAnchor.LowerRight, text.alignment);
        }

        /// <summary>
        /// JSON에서 fontSize를 빼면 기본값 0이 들어옴. 0 이하는 미지정으로 보고 기존 글자 크기를
        /// 유지해야 함. 그대로 0을 적용하면 legacy Text 글자가 보이지 않게 됨.
        /// </summary>
        [Test]
        public void fontSize를_지정하지_않으면_legacy_Text의_기존_글자_크기가_유지된다()
        {
            GameObject go = new GameObject("KeepLegacySize", typeof(RectTransform));
            _spawned.Add(go);
            Text text = go.AddComponent<Text>();
            text.fontSize = 40;

            _uiManager.SetText(go, new TextSetting { name = "KeepLegacySize", text = "크기 유지" });

            Assert.AreEqual("크기 유지", text.text, "fontSize 외 설정은 적용되어야 함");
            Assert.AreEqual(40, text.fontSize, "fontSize 미지정(0)이 기존 글자 크기를 덮어씀");
        }

        /// <summary>
        /// TMP_Text도 legacy Text와 같은 규칙으로, fontSize 미지정(0 이하)이면 기존 글자 크기를 유지해야 함.
        /// </summary>
        [Test]
        public void fontSize를_지정하지_않으면_TMP_Text의_기존_글자_크기가_유지된다()
        {
            GameObject go = new GameObject("KeepTmpSize", typeof(RectTransform));
            _spawned.Add(go);
            TextMeshProUGUI tmpText = go.AddComponent<TextMeshProUGUI>();
            tmpText.fontSize = 40f;

            _uiManager.SetTMPText(go, new TextSetting { name = "KeepTmpSize", text = "크기 유지" });

            Assert.AreEqual("크기 유지", tmpText.text, "fontSize 외 설정은 적용되어야 함");
            Assert.AreEqual(40f, tmpText.fontSize, 0.001f, "fontSize 미지정(0)이 기존 글자 크기를 덮어씀");
        }

        /// <summary>
        /// RectTransform 속성이 설정값대로 적용되어야 함.
        /// </summary>
        [Test]
        public void RectTransform_속성이_설정값대로_적용된다()
        {
            GameObject go = new GameObject("Placed");
            _spawned.Add(go);

            TextSetting setting = new TextSetting
            {
                name = "Placed",
                text = "x",
                position = new Vector2(120f, -45f),
                size = new Vector2(300f, 80f),
                scale = new Vector3(2f, 2f, 2f)
            };
            _uiManager.SetText(go, setting);

            Assert.IsTrue(go.TryGetComponent(out RectTransform rt), "SetText가 RectTransform을 붙여야 함");
            Assert.AreEqual(new Vector2(120f, -45f), rt.anchoredPosition);
            Assert.AreEqual(new Vector2(300f, 80f), rt.sizeDelta);
            Assert.AreEqual(new Vector3(2f, 2f, 2f), rt.localScale);
        }

        /// <summary>
        /// null 인자에 예외 없이 방어해야 함.
        /// </summary>
        [Test]
        public void null_인자를_받아도_예외가_발생하지_않는다()
        {
            Assert.DoesNotThrow(() => _uiManager.SetText(null, new TextSetting()));
            GameObject tmp = new GameObject("Tmp");
            _spawned.Add(tmp);

            Assert.DoesNotThrow(() => _uiManager.SetText(tmp, null));
            Assert.DoesNotThrow(() => _uiManager.SetImage(null, new ImageSetting()));
            Assert.DoesNotThrow(() => _uiManager.SetButton(null, new ButtonSetting()));
        }

        /// <summary>
        /// 이미지는 경로에 공백·한글·#·% 가 있어도 원본 크기와 방향 그대로, 밉맵 없이 읽혀야 함. compress면 압축 형식이 됨. Quality의 밉맵 제한과 네트워크 공유 경로에서도 같아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 이미지를_읽어_스프라이트로_만든다([Values(false, true)] bool compress, [Values(0, 1)] int mipmapLimit, [Values(false, true)] bool isNetworkPath, [Values("이미지 시험 #1+2.png", "이미지 %20 100%.png")] string fileName) => UniTask.ToCoroutine(async () =>
        {
            string path = Path.Combine(Application.temporaryCachePath, fileName);
            string imagePath = path;
            if (isNetworkPath)
            {
                // 관리 공유(C$)가 열려 있지 않은 PC에서는 네트워크 경로를 만들 수 없어 건너뜀.
                string folder = Path.GetDirectoryName(path);
                string sharedFolder = $"//localhost/{folder[0]}${folder.Substring(2)}".Replace('\\', '/');
                if (!Directory.Exists(sharedFolder)) Assert.Ignore("네트워크 공유 경로를 열 수 없음");
                imagePath = $"{sharedFolder}/{fileName}";
            }

            LogAssert.Expect(LogType.Error, new Regex("Dependencies were not injected"));
            Texture2D source = new Texture2D(8, 4, TextureFormat.RGBA32, false);
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 8; x++) source.SetPixel(x, y, y < 2 ? new Color(1f, 0f, 0f, 1f) : new Color(0f, 0f, 1f, 1f));
            }

            File.WriteAllBytes(path, source.EncodeToPNG());
            Object.DestroyImmediate(source);
            Image image = NewImage();
            int previousLimit = QualitySettings.globalTextureMipmapLimit;
            QualitySettings.globalTextureMipmapLimit = mipmapLimit;
            try
            {
                _uiManager.SetImage(image.gameObject, new ImageSetting { sourceImage = imagePath, size = new Vector2(8f, 4f) }, compress);
                await UniTask.WaitUntil(() => image.sprite).AwaitWithRealtimeTimeout(5f, "이미지가 적용되지 않음");

                Texture2D texture = image.sprite.texture;
                Assert.AreEqual(8, texture.width);
                Assert.AreEqual(4, texture.height);
                Assert.AreEqual(1, texture.mipmapCount, "쓰지 않는 밉맵이 만들어짐");
                Assert.IsFalse(texture.isReadable, "CPU 사본이 남음");
                Assert.AreEqual(compress, texture.format == TextureFormat.DXT5 || texture.format == TextureFormat.DXT1, $"형식 {texture.format}");
                RenderTexture rt = RenderTexture.GetTemporary(8, 4, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(texture, rt);
                Texture2D pixels = MediaPlayerTests.ReadPixels(rt);
                RenderTexture.ReleaseTemporary(rt);
                Color bottom = pixels.GetPixel(4, 0);
                Color top = pixels.GetPixel(4, 3);
                Assert.IsTrue(bottom.r > 0.9f && bottom.b < 0.1f, $"아래쪽이 빨강이 아님: {bottom}");
                Assert.IsTrue(top.b > 0.9f && top.r < 0.1f, $"위쪽이 파랑이 아님: {top}");
                Object.DestroyImmediate(pixels);
            }
            finally
            {
                QualitySettings.globalTextureMipmapLimit = previousLimit;
                File.Delete(path);
            }
        });

        /// <summary>
        /// 이미지로 풀 수 없거나 없는 파일이면 예외 없이 이미지를 비워 두어야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 깨진_이미지와_없는_이미지는_적용하지_않는다() => UniTask.ToCoroutine(async () =>
        {
            LogAssert.Expect(LogType.Error, new Regex("Dependencies were not injected"));
            string path = Path.Combine(Application.temporaryCachePath, "broken_image.png");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            Image broken = NewImage();
            Image missing = NewImage();
            try
            {
                _uiManager.SetImage(broken.gameObject, new ImageSetting { sourceImage = path });
                _uiManager.SetImage(missing.gameObject, new ImageSetting { sourceImage = path + ".none" });
                IDictionary loads = (IDictionary)typeof(UIManager).GetField("_activeSpriteLoads", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_uiManager);
                Assert.Greater(loads.Count, 0, "불러오기가 시작되지 않음");
                await UniTask.WaitUntil(() => loads.Count == 0).AwaitWithRealtimeTimeout(5f, "불러오기가 끝나지 않음");
                await UniTask.DelayFrame(2);

                Assert.IsFalse(broken.sprite);
                Assert.IsFalse(missing.sprite);
            }
            finally
            {
                File.Delete(path);
            }
        });

        /// <summary>
        /// 시험이 끝나면 지울 Image를 만듦.
        /// </summary>
        private Image NewImage()
        {
            GameObject go = new GameObject("Image", typeof(RectTransform));
            _spawned.Add(go);
            return go.AddComponent<Image>();
        }

        /// <summary>
        /// 캐시 해제가 예외 없이 반복 호출 가능해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator ClearSpriteCache는_반복_호출해도_안전하다() => UniTask.ToCoroutine(async () =>
        {
            // 이 테스트는 프레임을 넘기므로 Start()가 실행됨. 주입 없이 생성한 인스턴스이므로
            // 의존성 누락 안내 로그가 1회 출력되는 것이 정상 동작임.
            LogAssert.Expect(LogType.Error, new Regex("Dependencies were not injected"));

            _uiManager.ClearSpriteCache();
            _uiManager.ClearSpriteCache();

            await UniTask.Yield();

            _uiManager.ClearSpriteCache();
        });

        /// <summary>
        /// 주입 없이 컴포넌트만 붙인 경우, 원인 불명의 NullReferenceException 대신
        /// 무엇을 빠뜨렸는지 알려주는 오류가 출력되어야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 의존성_주입_누락시_안내_오류를_출력한다() => UniTask.ToCoroutine(async () =>
        {
            LogAssert.Expect(LogType.Error, new Regex("LifetimeScope"));

            // Start()가 실행되도록 한 프레임 넘김
            await UniTask.Yield();
            await UniTask.Yield();
        });

        /// <summary>
        /// SetButton으로 등록한 buttonSound가 클릭 시 SoundManager.PlaySFX로 실제 전달되는지 검증.
        /// PlaySFX는 키를 찾으면 비동기 로드를 시작하는데, 존재하지 않는 clipPath를 넣어 로드가
        /// 실패하도록 만들고 그 실패 로그(클립 경로 포함)를 관찰함으로써 클릭→SoundManager 연결을
        /// 검증함. 로컬 파일 미존재 실패가 동기적으로 확정된다고 가정하고 프레임을 넘기지 않던 예전
        /// 방식은, 앞선 테스트가 실제 오디오를 로드한 뒤에는 실패가 비동기로 확정되어 로그를 놓쳤음.
        /// 그래서 클릭 후 실시간으로 잠시 기다림. LogAssert.Expect는 등록 순서대로 대조하므로, 두 매니저
        /// (DI 없이 생성됨)의 Start()가 출력하는 의존성 누락 오류를 클릭 전에 먼저 나오게 해 순서를 고정함.
        /// 두 Start()의 호출 순서는 보장되지 않으므로 각 예상은 어느 쪽 메시지든 받아들임.
        /// </summary>
        [UnityTest]
        public IEnumerator 버튼_클릭시_buttonSound가_SoundManager로_전달된다() => UniTask.ToCoroutine(async () =>
        {
            Regex missingDependency = new Regex(@"\[UIManager\] Dependencies were not injected|\[SoundManager\] AppSettingsProvider was not injected");
            LogAssert.Expect(LogType.Error, missingDependency);
            LogAssert.Expect(LogType.Error, missingDependency);

            GameObject soundGo = new GameObject("SoundManagerForButtonTest");
            _spawned.Add(soundGo);
            SoundManager soundManager = soundGo.AddComponent<SoundManager>();

            SoundManagerTestHelper.SetLogger(soundManager);
            SetSoundManager(_uiManager, soundManager);
            SoundManagerTestHelper.SetSoundSetting(soundManager, "click", "sounds/UIManagerTests_존재하지않는파일.wav");

            GameObject buttonGo = new GameObject("SoundButton");
            _spawned.Add(buttonGo);

            ButtonSetting setting = new ButtonSetting { name = "SoundButton", buttonSound = "click" };
            _uiManager.SetButton(buttonGo, setting);

            // 두 매니저의 Start()가 실행되어 의존성 누락 오류가 먼저 출력되도록 프레임을 넘김.
            await UniTask.Yield();
            await UniTask.Yield();

            LogAssert.Expect(LogType.Error, new Regex("Failed to load sound.*UIManagerTests_존재하지않는파일"));

            Assert.IsTrue(buttonGo.TryGetComponent(out Button button), "SetButton이 Button을 붙여야 함");
            button.onClick.Invoke();

            await UniTask.Delay(1000, DelayType.UnscaledDeltaTime);
        });

        /// <summary>
        /// 배경 Image가 붙은 버튼에 텍스트를 설정하면, Graphic 충돌로 버튼 자신에는 Text를 붙일 수
        /// 없으므로 직계 자식 "Text"에 적용되어야 함. 예전에는 AddComponent가 null을 반환해
        /// 텍스트가 조용히 사라졌음. 다시 설정해도 자식이 중복 생성되면 안 됨.
        /// </summary>
        [Test]
        public void 배경과_텍스트를_함께_설정해도_버튼_텍스트가_적용된다()
        {
            GameObject buttonGo = new GameObject("BgTextButton");
            _spawned.Add(buttonGo);

            ButtonSetting setting = new ButtonSetting
            {
                name = "BgTextButton",
                buttonBackgroundImage = new ImageSetting { name = "Bg" },
                buttonText = new TextSetting { name = "Label", text = "확인" }
            };

            _uiManager.SetButton(buttonGo, setting);
            _uiManager.SetButton(buttonGo, setting);

            Transform child = buttonGo.transform.Find(UIManager.ButtonTextChildName);
            Assert.IsTrue(child, "버튼 텍스트 자식이 생성되어야 함");
            Assert.IsTrue(child.TryGetComponent(out Text text), "자식에 Text가 있어야 함");
            Assert.AreEqual("확인", text.text);
            Assert.AreEqual(1, buttonGo.transform.childCount, "재설정 시 텍스트 자식이 중복 생성되면 안 됨");
        }

        /// <summary>
        /// Unity 메뉴(UI > Legacy > Button)로 만든 버튼은 텍스트 자식 이름이 "Text (Legacy)"임.
        /// 이런 기존 버튼에 SetButton을 하면 새 "Text" 자식을 만들지 않고 기존 Text에 적용해야 함.
        /// 새로 만들면 두 텍스트가 겹쳐 보임.
        /// </summary>
        [Test]
        public void 이름이_다른_기존_텍스트_자식이_있으면_새로_만들지_않고_재사용한다()
        {
            GameObject buttonGo = new GameObject("LegacyButton");
            _spawned.Add(buttonGo);

            GameObject legacyTextGo = new GameObject("Text (Legacy)", typeof(RectTransform));
            legacyTextGo.transform.SetParent(buttonGo.transform, false);
            Text legacyText = legacyTextGo.AddComponent<Text>();
            legacyText.text = "Button";

            ButtonSetting setting = new ButtonSetting
            {
                name = "LegacyButton",
                buttonBackgroundImage = new ImageSetting { name = "Bg" },
                buttonText = new TextSetting { name = "Label", text = "확인" }
            };

            _uiManager.SetButton(buttonGo, setting);

            Assert.AreEqual(1, buttonGo.transform.childCount, "기존 텍스트 자식이 있으면 새 자식을 만들면 안 됨");
            Assert.AreEqual("확인", legacyText.text, "기존 Text에 설정이 적용되어야 함");
        }

        /// <summary>
        /// Unity 메뉴(UI > Button - TextMeshPro)로 만든 버튼은 루트에 Image, 자식 "Text (TMP)"에
        /// TextMeshProUGUI를 둠. 이런 버튼에 SetButton을 하면 legacy "Text" 자식을 새로 만들지 않고
        /// 기존 TMP 텍스트에 적용해야 함. 새로 만들면 TMP 글자 위에 legacy 글자가 겹침.
        /// </summary>
        [Test]
        public void TMP_텍스트_자식이_있으면_새로_만들지_않고_재사용한다()
        {
            GameObject buttonGo = new GameObject("TmpButton", typeof(RectTransform));
            _spawned.Add(buttonGo);
            buttonGo.AddComponent<Image>();

            GameObject tmpTextGo = new GameObject("Text (TMP)", typeof(RectTransform));
            tmpTextGo.transform.SetParent(buttonGo.transform, false);
            TextMeshProUGUI tmpText = tmpTextGo.AddComponent<TextMeshProUGUI>();
            tmpText.text = "Button";

            ButtonSetting setting = new ButtonSetting
            {
                name = "TmpButton",
                buttonText = new TextSetting { name = "Label", text = "확인" }
            };

            _uiManager.SetButton(buttonGo, setting);

            Assert.AreEqual(1, buttonGo.transform.childCount, "TMP 텍스트 자식이 있으면 legacy 자식을 새로 만들면 안 됨");
            Assert.AreEqual("확인", tmpText.text, "기존 TMP 텍스트에 설정이 적용되어야 함");
        }

        /// <summary>
        /// SoundManager가 씬에 없어(주입되지 않아) null인 상태로 buttonSound가 설정된 버튼을
        /// 클릭해도 예외가 발생하면 안 됨.
        /// </summary>
        [Test]
        public void SoundManager가_없어도_buttonSound_클릭시_예외가_발생하지_않는다()
        {
            GameObject buttonGo = new GameObject("SoundButtonNoManager");
            _spawned.Add(buttonGo);

            ButtonSetting setting = new ButtonSetting { name = "SoundButtonNoManager", buttonSound = "click" };
            _uiManager.SetButton(buttonGo, setting);

            Assert.IsTrue(buttonGo.TryGetComponent(out Button button), "SetButton이 Button을 붙여야 함");
            Assert.DoesNotThrow(() => button.onClick.Invoke());
        }

        /// <summary>
        /// 같은 이름의 버튼을 다른 효과음으로 다시 설정하면 클릭 시 새 효과음을 재생해야 함. 예전에는 클릭 콜백을 버튼 이름만으로
        /// 캐시해, 씬마다 같은 이름 버튼("Back" 등)의 효과음이 달라도 처음 설정한 효과음이 났음.
        /// 효과음 로드 실패 로그(클립 경로 포함)로 어느 효과음이 재생됐는지 확인함.
        /// </summary>
        [UnityTest]
        public IEnumerator 같은_이름_버튼을_다른_효과음으로_다시_설정하면_새_효과음을_쓴다() => UniTask.ToCoroutine(async () =>
        {
            Regex missingDependency = new Regex(@"\[UIManager\] Dependencies were not injected|\[SoundManager\] AppSettingsProvider was not injected");
            LogAssert.Expect(LogType.Error, missingDependency);
            LogAssert.Expect(LogType.Error, missingDependency);

            GameObject soundGo = new GameObject("SoundManagerForResetButtonTest");
            _spawned.Add(soundGo);
            SoundManager soundManager = soundGo.AddComponent<SoundManager>();

            SoundManagerTestHelper.SetLogger(soundManager);
            SetSoundManager(_uiManager, soundManager);
            SoundManagerTestHelper.SetSoundSetting(soundManager, "first", "sounds/UIManagerTests_first_없음.wav");
            SoundManagerTestHelper.SetSoundSetting(soundManager, "second", "sounds/UIManagerTests_second_없음.wav");

            GameObject buttonGo = new GameObject("Back");
            _spawned.Add(buttonGo);

            _uiManager.SetButton(buttonGo, new ButtonSetting { name = "Back", buttonSound = "first" });
            _uiManager.SetButton(buttonGo, new ButtonSetting { name = "Back", buttonSound = "second" });

            // 두 매니저의 Start()가 실행되어 의존성 누락 오류가 먼저 출력되도록 프레임을 넘김.
            await UniTask.Yield();
            await UniTask.Yield();

            LogAssert.Expect(LogType.Error, new Regex("Failed to load sound.*UIManagerTests_second_없음"));

            Assert.IsTrue(buttonGo.TryGetComponent(out Button button), "SetButton이 Button을 붙여야 함");
            button.onClick.Invoke();

            await UniTask.Delay(1000, DelayType.UnscaledDeltaTime);
        });

        /// <summary>
        /// 대상에 다른 Graphic(Text 등)이 이미 있으면 Image·RawImage를 붙일 수 없음. 예전에는 AddComponent가 null을 돌려줘
        /// 다음 줄에서 NullReferenceException이 났음. 예외 없이 건너뛰고 기존 Graphic은 그대로 둬야 함.
        /// </summary>
        [Test]
        public void 다른_Graphic이_있는_대상은_예외_없이_건너뛴다()
        {
            GameObject go = new GameObject("HasText", typeof(RectTransform));
            _spawned.Add(go);
            go.AddComponent<Text>();

            Assert.DoesNotThrow(() => _uiManager.SetImage(go, new ImageSetting { name = "HasText" }));
            Assert.DoesNotThrow(() => _uiManager.SetButton(go, new ButtonSetting
            {
                name = "HasText",
                buttonBackgroundImage = new ImageSetting { name = "Bg" }
            }));

            Assert.IsFalse(go.TryGetComponent(out Image _), "다른 Graphic이 있는데 Image가 붙음");
            Assert.IsTrue(go.TryGetComponent(out Text _), "기존 Text가 사라짐");
        }

        /// <summary>
        /// 새로 붙이는 표시용 Graphic(이미지·글자)은 입력을 받지 않으므로 raycastTarget을 꺼야 함. 켜 두면 아래 버튼의 클릭을
        /// 가로채고 터치마다 레이캐스트 검사 대상이 늘어남. 버튼 배경 Image는 클릭을 받는 대상이므로 켜야 함.
        /// </summary>
        [Test]
        public void 새로_붙인_표시용_Graphic은_raycastTarget이_꺼지고_버튼_배경은_켜진다()
        {
            GameObject imageGo = new GameObject("Picture", typeof(RectTransform));
            _spawned.Add(imageGo);
            GameObject textGo = new GameObject("Caption", typeof(RectTransform));
            _spawned.Add(textGo);
            GameObject buttonGo = new GameObject("Confirm", typeof(RectTransform));
            _spawned.Add(buttonGo);

            _uiManager.SetImage(imageGo, new ImageSetting { name = "Picture" });
            _uiManager.SetText(textGo, new TextSetting { name = "Caption", text = "안내" });
            _uiManager.SetButton(buttonGo, new ButtonSetting { name = "Confirm", buttonBackgroundImage = new ImageSetting { name = "Bg" } });

            Assert.IsTrue(imageGo.TryGetComponent(out Image image));
            Assert.IsFalse(image.raycastTarget, "표시용 이미지가 클릭을 가로챔");
            Assert.IsTrue(textGo.TryGetComponent(out Text text));
            Assert.IsFalse(text.raycastTarget, "표시용 글자가 클릭을 가로챔");
            Assert.IsTrue(buttonGo.TryGetComponent(out Image background));
            Assert.IsTrue(background.raycastTarget, "버튼 배경이 클릭을 받지 못함");
        }

        // --- 헬퍼 ---

        private GameObject SetText(string name, string fontName, string content = "text",
            int fontSize = 20, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            GameObject go = new GameObject(name);
            _spawned.Add(go);

            TextSetting setting = new TextSetting
            {
                name = name,
                text = content,
                fontName = fontName,
                fontSize = fontSize,
                alignment = alignment,
                size = new Vector2(200f, 40f),
                scale = Vector3.one
            };
            _uiManager.SetText(go, setting);

            return go;
        }

        /// <summary>
        /// 실제 파일 로드 없이 '설정 로드 완료' 상태를 재현함.
        /// </summary>
        private void SimulateSettingsLoaded(string key, string address)
        {
            FontSetting[] fonts = { new FontSetting { key = key, address = address } };

            typeof(UIManager).GetMethod("CacheFontAddresses", Nonpublic)
                .Invoke(_uiManager, new object[] { fonts });
            typeof(UIManager).GetField("_isSettingsLoaded", Nonpublic)
                .SetValue(_uiManager, true);
            typeof(UIManager).GetMethod("DiscardUnknownPendingFonts", Nonpublic)
                .Invoke(_uiManager, null);
        }

        private bool GetIsSettingsLoaded()
        {
            return (bool)typeof(UIManager).GetField("_isSettingsLoaded", Nonpublic).GetValue(_uiManager);
        }

        private ICollection<string> GetPendingKeys()
        {
            FieldInfo field = typeof(UIManager).GetField("_pendingLabels", Nonpublic);
            Dictionary<string, HashSet<Text>> dict = (Dictionary<string, HashSet<Text>>)field.GetValue(_uiManager);
            return dict.Keys;
        }

        private int GetPendingKeyCount()
        {
            return GetPendingKeys().Count;
        }

        private static void SetSoundManager(UIManager uiManager, SoundManager soundManager)
        {
            typeof(UIManager).GetField("_soundManager", Nonpublic).SetValue(uiManager, soundManager);
        }

        /// <summary>
        /// useHardwareDecoding 키 이름이 필드와 맞는지, 키가 없으면 꺼진 채(false)로 남아 기존 동작과 같은지 확인함.
        /// </summary>
        [Test]
        public void Settings_json_useHardwareDecoding_키를_읽고_키가_없으면_끈다()
        {
            Settings configured = JsonUtility.FromJson<Settings>("{\"useHardwareDecoding\":true}");
            Assert.IsTrue(configured.useHardwareDecoding);

            Settings missing = JsonUtility.FromJson<Settings>("{\"resetTime\":90}");
            Assert.IsFalse(missing.useHardwareDecoding);
        }

        /// <summary>
        /// SetVideo는 대상에 MediaPlayer·MediaRawImage를 붙여 영상을 재생하고, RawImage에 재생기 그림을 보여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator SetVideo는_MediaPlayer로_영상을_재생한다() => UniTask.ToCoroutine(async () =>
        {
            // 프레임을 넘기므로 주입 없이 만든 UIManager의 의존성 누락 안내가 한 번 나옴.
            LogAssert.Expect(LogType.Error, new Regex("Dependencies were not injected"));
            GameObject target = new GameObject("VideoTarget");
            _spawned.Add(target);
            VideoSetting setting = new VideoSetting
            {
                name = "IntroVideo",
                fileName = Path.Combine(MediaPlayerTests.GetMediaFolder(), "frame_index_h264.mp4"),
                size = new Vector2(128f, 64f),
            };

            _uiManager.SetVideo(target, setting);

            Assert.IsTrue(target.TryGetComponent(out MediaPlayer player), "MediaPlayer를 붙이지 않음");
            Assert.IsTrue(target.TryGetComponent(out MediaRawImage display), "MediaRawImage를 붙이지 않음");
            Assert.IsTrue(target.TryGetComponent(out RawImage rawImage), "RawImage를 붙이지 않음");
            Assert.AreEqual(player, display.Player);
            Assert.AreEqual(new Vector2(128f, 64f), rawImage.rectTransform.sizeDelta);

            await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
            Assert.IsTrue(rawImage.enabled, "그림이 없는 동안 RawImage가 꺼짐");

            await UniTask.WaitUntil(() => player.State.CurrentValue == MediaState.Playing).AwaitWithRealtimeTimeout(10f, "재생하지 않음");
            // 그림이 없는 동안은 기본 텍스처가 들어 있으므로, 재생기 텍스처로 바뀔 때까지 기다림.
            await UniTask.WaitUntil(() => player.Texture && ReferenceEquals(rawImage.texture, player.Texture)).AwaitWithRealtimeTimeout(10f, "RawImage에 재생기 그림이 없음");
            Assert.IsTrue(rawImage.enabled);
        });

        /// <summary>
        /// 설정을 읽은 뒤의 SetVideo는 부른 자리에서 바로 열고(호출 직후 Closed가 아님), useHardwareDecoding이 켜져 있으면
        /// 하드웨어 디코딩으로 열어야 함. Direct3D 11이 아니면 하드웨어 디코딩이 없으므로 건너뜀.
        /// </summary>
        [UnityTest]
        public IEnumerator SetVideo는_useHardwareDecoding이_켜져_있으면_하드웨어_디코딩으로_연다() => UniTask.ToCoroutine(async () =>
        {
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11) Assert.Ignore("Direct3D 11이 아님");

            LogAssert.Expect(LogType.Error, new Regex("Dependencies were not injected"));
            typeof(UIManager).GetField("_isSettingsLoaded", Nonpublic).SetValue(_uiManager, true);
            typeof(UIManager).GetField("_useHardwareDecoding", Nonpublic).SetValue(_uiManager, true);
            GameObject target = new GameObject("HardwareVideoTarget");
            _spawned.Add(target);
            VideoSetting setting = new VideoSetting
            {
                name = "HardwareVideo",
                fileName = Path.Combine(MediaPlayerTests.GetMediaFolder(), "frame_index_h264_1024.mp4"),
                size = new Vector2(128f, 64f),
            };

            _uiManager.SetVideo(target, setting);

            Assert.IsTrue(target.TryGetComponent(out MediaPlayer player), "MediaPlayer를 붙이지 않음");
            Assert.AreNotEqual(MediaState.Closed, player.State.CurrentValue, "부른 자리에서 열기를 시작하지 않음");

            await UniTask.WaitUntil(() => player.State.CurrentValue == MediaState.Playing).AwaitWithRealtimeTimeout(10f, "재생하지 않음");
            Assert.IsTrue(player.IsHardwareDecoding, "하드웨어 디코딩으로 열리지 않음");
        });

        /// <summary>
        /// 설정을 아직 읽는 중에 부른 SetVideo는 바로 열지 않고 읽기가 끝난 뒤 영상을 열어야 함. 설정 파일이 없는 프로젝트에서는
        /// 대체 설정 오류 로그가 나오므로 로그는 따지지 않음.
        /// </summary>
        [UnityTest]
        public IEnumerator SetVideo는_설정을_읽는_중이면_읽은_뒤_연다() => UniTask.ToCoroutine(async () =>
        {
            // 주입 없이 만든 UIManager의 의존성 누락 안내는 Start에서 이미 나왔고, 그 뒤 설정 파일 오류 로그는 따지지 않음.
            LogAssert.Expect(LogType.Error, new Regex("Dependencies were not injected"));
            LogAssert.ignoreFailingMessages = true;
            using (AppSettingsProvider provider = new AppSettingsProvider())
            {
                typeof(UIManager).GetField("_settingsProvider", Nonpublic).SetValue(_uiManager, provider);
                MediaPlayer player = SetSmallVideo("WaitingVideoTarget");
                Assert.AreEqual(MediaState.Closed, player.State.CurrentValue, "설정을 읽기 전에 열기를 시작함");

                await UniTask.WaitUntil(() => player.State.CurrentValue == MediaState.Playing).AwaitWithRealtimeTimeout(10f, "설정을 읽은 뒤 재생하지 않음");
            }
        });

        /// <summary>
        /// 읽기를 시작하기 전에 정리된 설정 제공자를 써도 SetVideo는 하드웨어 디코딩 없이 영상을 열어야 하고, 두 번째 호출도 같아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator SetVideo는_정리된_설정_제공자에도_연다() => UniTask.ToCoroutine(async () =>
        {
            LogAssert.Expect(LogType.Error, new Regex("Dependencies were not injected"));
            AppSettingsProvider provider = new AppSettingsProvider();
            provider.Dispose();
            typeof(UIManager).GetField("_settingsProvider", Nonpublic).SetValue(_uiManager, provider);
            MediaPlayer player = SetSmallVideo("DisposedSettingsVideoTarget");

            MediaPlayer second = SetSmallVideo("DisposedSettingsSecondTarget");

            await UniTask.WaitUntil(() => player.State.CurrentValue == MediaState.Playing).AwaitWithRealtimeTimeout(10f, "정리된 설정 제공자로 재생하지 않음");
            await UniTask.WaitUntil(() => second.State.CurrentValue == MediaState.Playing).AwaitWithRealtimeTimeout(10f, "두 번째 영상을 재생하지 않음");
            Assert.IsFalse(player.IsHardwareDecoding);
        });

        /// <summary>
        /// 작은 시험 영상을 SetVideo로 열고 붙은 MediaPlayer를 돌려줌.
        /// </summary>
        private MediaPlayer SetSmallVideo(string targetName)
        {
            GameObject target = new GameObject(targetName);
            _spawned.Add(target);
            VideoSetting setting = new VideoSetting
            {
                name = targetName,
                fileName = Path.Combine(MediaPlayerTests.GetMediaFolder(), "frame_index_h264.mp4"),
                size = new Vector2(128f, 64f),
            };

            _uiManager.SetVideo(target, setting);

            Assert.IsTrue(target.TryGetComponent(out MediaPlayer player), "MediaPlayer를 붙이지 않음");
            return player;
        }
    }
}
