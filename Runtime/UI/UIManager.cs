using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Text;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TMPro;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;
using HuliacDev.Video;
using VContainer;
using HuliacDev.Data;
using HuliacDev.Utils;
using ZLogger;

namespace HuliacDev.UI
{
    public class UIManager : MonoBehaviour
    {
        /// <summary>SetButton이 버튼 텍스트를 찾고 만드는 직계 자식 오브젝트 이름.</summary>
        public const string ButtonTextChildName = "Text";

        private static readonly ProfilerMarker CreateSpriteMarker = new ProfilerMarker("UIManager.CreateSprite");

        private readonly Dictionary<string, string> _fontAddresses = new Dictionary<string, string>();

        private readonly Dictionary<string, Font> _loadedFonts = new Dictionary<string, Font>();
        private readonly Dictionary<string, TMP_FontAsset> _loadedTMPFonts = new Dictionary<string, TMP_FontAsset>();
        private readonly List<AsyncOperationHandle> _fontHandles = new List<AsyncOperationHandle>();

        private readonly Dictionary<string, HashSet<Text>> _pendingLabels = new Dictionary<string, HashSet<Text>>();
        private readonly Dictionary<string, HashSet<TMP_Text>> _pendingTMPLabels = new Dictionary<string, HashSet<TMP_Text>>();

        // 버튼 이름과 효과음 키가 모두 같을 때만 클릭 콜백을 재사용함. 이름만 키로 쓰면 같은 이름의 버튼을 다른 효과음으로
        // 다시 설정해도 처음 만든 콜백(처음 효과음)이 남음.
        private readonly Dictionary<(string buttonName, string buttonSound), UnityEngine.Events.UnityAction> _buttonActions =
            new Dictionary<(string buttonName, string buttonSound), UnityEngine.Events.UnityAction>();

        private readonly Dictionary<string, Sprite> _cachedSprites = new Dictionary<string, Sprite>();
        // Image마다 마지막으로 요청한 그림(읽는 동안만 들어 있음)
        private readonly Dictionary<Image, string> _latestSpriteSources = new Dictionary<Image, string>();

        // 진행 중인 로드를 공유하는 소스로 UniTask 대신 Task를 사용함.
        // UniTask는 완료 전에 여러 소비자가 await하면 continuation이 중복 등록되어
        // InvalidOperationException("Already continuation registered")이 발생함.
        // Task는 다중 awaiter를 기본 지원함. (AppSettingsProvider와 동일한 이유)
        private readonly Dictionary<string, Task<Sprite>> _activeSpriteLoads =
            new Dictionary<string, Task<Sprite>>();

        private ILogger<UIManager> _logger;
        private ILogger<MediaPlayer> _mediaPlayerLogger;
        private AppSettingsProvider _settingsProvider;
        private SoundManager _soundManager;

        private bool _isOriginal;

        // 설정 로드 완료 여부. 로드 전에는 폰트 키의 유효성을 판단할 수 없으므로
        // 이 플래그가 false인 동안에는 검증 없이 대기열에 등록함.
        private bool _isSettingsLoaded;
        private bool _useHardwareDecoding;

        /// <summary>
        /// VContainer 의존성 주입.
        /// 로거(SetVideo가 붙이는 MediaPlayer용 포함)와 설정 제공자 할당.
        /// SoundManager는 씬에 없을 수 있는 선택 매니저이므로 IObjectResolver를 통해
        /// ResolveOrDefault로 조회함 — 등록되어 있지 않으면 예외 없이 null이 되고,
        /// 버튼 클릭 시 사운드 재생만 건너뜀(<see cref="OnButtonClicked"/> 참고).
        /// </summary>
        [Inject]
        public virtual void Construct(ILogger<UIManager> logger, ILogger<MediaPlayer> mediaPlayerLogger, AppSettingsProvider settingsProvider,
            IObjectResolver resolver)
        {
            _logger = logger;
            _mediaPlayerLogger = mediaPlayerLogger;
            _settingsProvider = settingsProvider;
            _soundManager = resolver.ResolveOrDefault<SoundManager>();
        }

        /// <summary>
        /// 씬 전환 시 UI 매니저 파괴를 방지함.
        /// 중복 생성 시 기존 객체를 보존하고 새로 생성된 객체를 파괴함.
        /// </summary>
        protected virtual void Awake()
        {
            if (SingletonGuard<UIManager>.CheckDuplicate(this, out _isOriginal))
            {
                return;
            }
        }

        /// <summary>
        /// 설정 로드 및 폰트 프리로드를 시작함.
        /// 의존성 주입은 Awake 이후에 완료되므로 Start에서 호출함.
        /// </summary>
        protected virtual void Start()
        {
            if (!_isOriginal) return;
            // 주입 없이 컴포넌트만 붙인 경우 원인을 알기 어려운 NullReferenceException이 발생하므로
            // 무엇을 빠뜨렸는지 알려주고 중단함.
            if (_settingsProvider == null)
            {
                if (_logger != null)
                {
                    _logger.ZLogError($"[UIManager] AppSettingsProvider was not injected. Check that RegisterComponentInHierarchy<UIManager>() is registered on the LifetimeScope.");
                }
                else
                {
                    Debug.LogError("[UIManager] Dependencies were not injected. Check that RegisterComponentInHierarchy<UIManager>() is registered on the LifetimeScope.");
                }
                return;
            }

            LoadSettingsAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// 환경 설정을 비동기 로드하여 폰트 주소를 캐싱하고 프리로드를 시작함.
        /// </summary>
        protected virtual async UniTaskVoid LoadSettingsAsync(CancellationToken cancellationToken)
        {
            try
            {
                Settings settings = await _settingsProvider.GetAsync(cancellationToken);

                if (settings == null)
                {
                    if (_logger != null) _logger.ZLogWarning($"[UIManager] Failed to load settings.json");
                    return;
                }

                CacheFontAddresses(settings.fonts);
                _useHardwareDecoding = settings.useHardwareDecoding;
                _isSettingsLoaded = true;
                DiscardUnknownPendingFonts();

                if (_logger != null) _logger.ZLogInformation($"[UIManager] Settings loaded successfully.");

                await PreloadFontsAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // 오브젝트 파괴로 인한 정상적인 취소
            }
            catch (ObjectDisposedException)
            {
                // 설정 제공자가 먼저 정리됨(컨테이너 파기): 설정 없이 둠.
            }
        }

        /// <summary>
        /// 설정의 폰트 목록을 키-주소 딕셔너리로 변환하여 캐싱함.
        /// </summary>
        protected virtual void CacheFontAddresses(FontSetting[] fonts)
        {
            if (fonts == null) return;

            foreach (FontSetting font in fonts)
            {
                if (font == null || string.IsNullOrEmpty(font.key) || string.IsNullOrEmpty(font.address))
                {
                    if (_logger != null) _logger.ZLogWarning($"[UIManager] A fonts entry in Settings.json has no key or address; skipped.");
                    continue;
                }

                if (_fontAddresses.ContainsKey(font.key))
                {
                    if (_logger != null) _logger.ZLogWarning($"[UIManager] Duplicate font key in Settings.json; the last entry is used: {font.key}");
                }

                _fontAddresses[font.key] = font.address;
            }
        }

        /// <summary>
        /// 설정 로드 전에 검증 없이 대기열에 등록됐던 항목 중,
        /// 실제 설정에 존재하지 않는 폰트 키를 정리하고 경고를 남김.
        /// </summary>
        protected virtual void DiscardUnknownPendingFonts()
        {
            DiscardUnknownFromDictionary(_pendingLabels);
            DiscardUnknownFromDictionary(_pendingTMPLabels);
        }

        /// <summary>
        /// 대기열 딕셔너리에서 설정에 없는 폰트 키 항목을 제거하고 경고를 남김.
        /// </summary>
        protected virtual void DiscardUnknownFromDictionary<TLabel>(Dictionary<string, HashSet<TLabel>> dict)
        {
            if (dict.Count == 0) return;

            List<string> unknownKeys = null;

            foreach (KeyValuePair<string, HashSet<TLabel>> pair in dict)
            {
                if (_fontAddresses.ContainsKey(pair.Key)) continue;

                if (unknownKeys == null) unknownKeys = new List<string>();
                unknownKeys.Add(pair.Key);
            }

            if (unknownKeys == null) return;

            foreach (string key in unknownKeys)
            {
                dict.Remove(key);

                if (_logger != null)
                    _logger.ZLogWarning($"[UIManager] Unknown font key in settings: {key}. Pending labels discarded.");
            }
        }

        /// <summary>
        /// 설정된 모든 폰트를 병렬로 비동기 로드함.
        /// 로딩 속도 최적화 목적.
        /// </summary>
        protected virtual async UniTask PreloadFontsAsync(CancellationToken cancellationToken)
        {
            if (_fontAddresses.Count == 0) return;

            List<UniTask> tasks = new List<UniTask>(_fontAddresses.Count);

            foreach (KeyValuePair<string, string> pair in _fontAddresses)
            {
                tasks.Add(LoadSingleFontAsync(pair.Key, pair.Value, cancellationToken));
            }

            // 모든 폰트가 동시에 로드되도록 병렬 대기
            await UniTask.WhenAll(tasks);
        }

        /// <summary>
        /// Addressable 시스템을 통해 단일 폰트 에셋(Font 또는 TMP_FontAsset)을 비동기 로드함.
        /// </summary>
        protected virtual async UniTask LoadSingleFontAsync(string key, string address, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(address)) return;

            try
            {
                AsyncOperationHandle<UnityEngine.Object> handle = Addressables.LoadAssetAsync<UnityEngine.Object>(address);
                _fontHandles.Add(handle);

                // 로드 완료를 기다린 뒤 handle.Result로 결과를 읽음.
                await handle.ToUniTask(cancellationToken: cancellationToken);

                UnityEngine.Object loadedAsset = handle.Result;

                if (loadedAsset is Font loadedFont)
                {
                    CacheFont(key, loadedFont);
                    ApplyPendingFonts(key, loadedFont);
                }
                else if (loadedAsset is TMP_FontAsset loadedTmpFont)
                {
                    CacheTMPFont(key, loadedTmpFont);
                    ApplyPendingTMPFonts(key, loadedTmpFont);
                }
                else if (loadedAsset)
                {
                    if (_logger != null) _logger.ZLogWarning($"[UIManager] Asset loaded for {key} is neither Font nor TMP_FontAsset: {loadedAsset.GetType().Name}");
                }
                else
                {
                    if (_logger != null) _logger.ZLogError($"[UIManager] Font loaded but result is null: {address}");
                }
            }
            catch (OperationCanceledException)
            {
                // 파괴 시 정상 취소 처리
            }
            catch (Exception e)
            {
                if (_logger != null)
                    _logger.ZLogError($"[UIManager] Failed to load font: {address}. Error: {e.Message}");
            }
        }

        /// <summary>
        /// 로드된 폰트를 딕셔너리에 보관함.
        /// </summary>
        protected virtual void CacheFont(string key, Font loadedFont)
        {
            if (!_loadedFonts.ContainsKey(key))
            {
                _loadedFonts.Add(key, loadedFont);
            }
        }

        /// <summary>
        /// 로드된 TMP 폰트를 딕셔너리에 보관함.
        /// </summary>
        protected virtual void CacheTMPFont(string key, TMP_FontAsset loadedFont)
        {
            if (!_loadedTMPFonts.ContainsKey(key))
            {
                _loadedTMPFonts.Add(key, loadedFont);
            }
        }

        /// <summary>
        /// 로드 이전에 폰트를 요청하고 대기 중이던 텍스트 컴포넌트들에 폰트를 일괄 적용함.
        /// </summary>
        protected virtual void ApplyPendingFonts(string key, Font loadedFont)
        {
            ApplyPendingFontsGeneric(key, loadedFont, _pendingLabels, (txt, font) => txt.font = font);
            // 같은 키를 기다리던 다른 종류의 텍스트는 이 폰트를 쓸 수 없으므로 대기열에서 빼고 알림
            if (_pendingTMPLabels.Remove(key) && _logger != null)
            {
                _logger.ZLogWarning($"[UIManager] Font key {key} is a legacy Font; TMP texts waiting for it were not changed.");
            }
        }

        /// <summary>
        /// 로드 이전에 TMP 폰트를 요청하고 대기 중이던 컴포넌트들에 폰트를 일괄 적용함.
        /// </summary>
        protected virtual void ApplyPendingTMPFonts(string key, TMP_FontAsset loadedFont)
        {
            ApplyPendingFontsGeneric(key, loadedFont, _pendingTMPLabels, (txt, font) => txt.font = font);
            if (_pendingLabels.Remove(key) && _logger != null)
            {
                _logger.ZLogWarning($"[UIManager] Font key {key} is a TMP font asset; legacy Texts waiting for it were not changed.");
            }
        }

        /// <summary>
        /// 대기열에 있던 컴포넌트에 로드된 폰트를 적용하고 해당 키의 대기열을 비움.
        /// </summary>
        protected virtual void ApplyPendingFontsGeneric<TComponent, TFontAsset>(
            string key,
            TFontAsset loadedFont,
            Dictionary<string, HashSet<TComponent>> pendingDict,
            Action<TComponent, TFontAsset> assignAction) where TComponent : Component
        {
            if (!pendingDict.TryGetValue(key, out HashSet<TComponent> waitingSet)) return;

            foreach (TComponent comp in waitingSet)
            {
                if (comp)
                {
                    assignAction(comp, loadedFont);
                }
            }

            pendingDict.Remove(key);
        }

        #region Set Methods (Configuration)

        /// <summary>
        /// 이미지 UI 요소 속성 설정 및 비동기 텍스처 로드 적용.
        /// </summary>
        public virtual void SetImage(GameObject target, ImageSetting setting, bool compress = false)
        {
            if (!target)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] Target GameObject is null. Cannot set image: {(setting != null ? setting.name : "(no setting)")}");
                return;
            }

            if (setting == null)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] ImageSetting is null. Cannot set image on: {target.name}");
                return;
            }

            target.name = setting.name;

            if (!target.TryGetComponent(out RectTransform rt))
            {
                rt = target.AddComponent<RectTransform>();
            }

            ApplyTransform(rt, setting);

            if (!TryGetOrAddGraphic(target, IsInteractive(target), out Image img)) return;

            img.color = setting.color;
            img.type = (Image.Type)setting.type;

            ApplySpriteAsync(img, setting.sourceImage, this.GetCancellationTokenOnDestroy(), compress).Forget();
        }

        /// <summary>
        /// 텍스트 UI 요소의 속성, 변환 및 폰트를 설정함.
        /// </summary>
        public virtual void SetText(GameObject target, TextSetting setting)
        {
            if (!target)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] Target GameObject is null. Cannot set text: {(setting != null ? setting.name : "(no setting)")}");
                return;
            }

            if (setting == null)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] TextSetting is null. Cannot set text on: {target.name}");
                return;
            }

            target.name = setting.name;

            if (!target.TryGetComponent(out RectTransform rt))
            {
                rt = target.AddComponent<RectTransform>();
            }

            ApplyTransform(rt, setting);

            if (!TryGetOrAddGraphic(target, IsInteractive(target), out Text txt)) return;

            ApplyTextSettings(txt, setting);
        }

        /// <summary>
        /// TextMeshPro UI 요소의 속성, 변환 및 폰트를 설정함.
        /// </summary>
        public virtual void SetTMPText(GameObject target, TextSetting setting)
        {
            if (!target)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] Target GameObject is null. Cannot set TMP text: {(setting != null ? setting.name : "(no setting)")}");
                return;
            }

            if (setting == null)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] TextSetting is null. Cannot set TMP text on: {target.name}");
                return;
            }

            target.name = setting.name;

            if (!target.TryGetComponent(out RectTransform rt))
            {
                rt = target.AddComponent<RectTransform>();
            }

            ApplyTransform(rt, setting);

            if (!target.TryGetComponent(out TMP_Text txt))
            {
                if (!TryGetOrAddGraphic(target, IsInteractive(target), out TextMeshProUGUI addedText)) return;
                txt = addedText;
            }

            ApplyTMPTextSettings(txt, setting);
        }

        /// <summary>
        /// 버튼 UI 요소의 위치, 배경, 텍스트 및 이벤트를 설정함.
        /// 버튼의 onClick 리스너를 모두 지우고 다시 붙이므로, 프로젝트 코드의 AddListener는 SetButton 뒤에 부름(Inspector에 연결한 것은 남음).
        /// </summary>
        public virtual void SetButton(GameObject target, ButtonSetting setting)
        {
            if (!target)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] Target GameObject is null. Cannot set button: {(setting != null ? setting.name : "(no setting)")}");
                return;
            }

            if (setting == null)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] ButtonSetting is null. Cannot set button on: {target.name}");
                return;
            }

            target.name = setting.name;

            if (!target.TryGetComponent(out RectTransform rt))
            {
                rt = target.AddComponent<RectTransform>();
            }

            ApplyTransform(rt, setting);

            ApplyButtonBackground(target, setting.buttonBackgroundImage);
            ApplyButtonText(target, setting.buttonText);
            ConfigureButtonListener(target, setting.name, setting.buttonSound);
        }

        /// <summary>
        /// 버튼의 배경 이미지와 색상을 적용함.
        /// </summary>
        protected virtual void ApplyButtonBackground(GameObject target, ImageSetting bgSetting)
        {
            if (bgSetting == null) return;

            // 배경 Image는 버튼이 클릭을 받는 대상이므로 raycastTarget을 켬.
            if (!TryGetOrAddGraphic(target, true, out Image bgImg)) return;

            bgImg.color = bgSetting.color;
            ApplySpriteAsync(bgImg, bgSetting.sourceImage, this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// 버튼의 텍스트 컴포넌트(legacy Text 또는 TMP_Text) 설정을 적용함.
        /// 기존 텍스트를 찾지 못했을 때만 legacy "Text" 자식을 새로 만듦. 버튼 자신에 Text를 붙이지 않는 이유:
        /// 배경 Image가 이미 붙어 있으면 Graphic 컴포넌트는 한 오브젝트에 둘을 둘 수 없어
        /// AddComponent가 null을 반환하고 텍스트가 사라짐.
        /// </summary>
        protected virtual void ApplyButtonText(GameObject target, TextSetting textSetting)
        {
            if (textSetting == null) return;

            if (TryFindButtonText(target, out Text legacyText, out TMP_Text tmpText))
            {
                if (legacyText)
                {
                    ApplyTextSettings(legacyText, textSetting);
                }
                else
                {
                    ApplyTMPTextSettings(tmpText, textSetting);
                }
                return;
            }

            ApplyTextSettings(CreateButtonTextChild(target), textSetting);
        }

        /// <summary>
        /// 버튼 자신 → 직계 자식 "Text" → 그 밖의 직계 자식 순으로 텍스트 컴포넌트를 찾음.
        /// 각 단계에서 legacy Text와 TMP_Text를 함께 확인하여, Unity 메뉴가 만드는 "Text (Legacy)"와
        /// "Text (TMP)"처럼 이름이 다른 기존 버튼에 새 자식이 생겨 글자가 겹치지 않게 함.
        /// 손자 이하 계층은 보지 않음. 찾으면 둘 중 하나만 채워서 true를 반환함.
        /// </summary>
        private static bool TryFindButtonText(GameObject target, out Text legacyText, out TMP_Text tmpText)
        {
            if (TryGetTextComponent(target.transform, out legacyText, out tmpText)) return true;

            Transform named = target.transform.Find(ButtonTextChildName);
            if (named && TryGetTextComponent(named, out legacyText, out tmpText)) return true;

            foreach (Transform child in target.transform)
            {
                if (TryGetTextComponent(child, out legacyText, out tmpText)) return true;
            }

            legacyText = null;
            tmpText = null;
            return false;
        }

        /// <summary>
        /// 한 오브젝트에서 legacy Text를 먼저, 없으면 TMP_Text를 찾음.
        /// 둘 다 Graphic이라 한 오브젝트에 함께 붙을 수 없으므로 실제로 둘이 겹칠 일은 없고,
        /// 순서는 텍스트를 찾지 못했을 때 CreateButtonTextChild가 새로 만드는 쪽(legacy "Text")과 맞춘 것일 뿐임.
        /// </summary>
        private static bool TryGetTextComponent(Transform candidate, out Text legacyText, out TMP_Text tmpText)
        {
            tmpText = null;
            if (candidate.TryGetComponent(out legacyText)) return true;

            return candidate.TryGetComponent(out tmpText);
        }

        /// <summary>
        /// 버튼 영역 전체를 채우는 텍스트 전용 자식 오브젝트를 만들고 그 Text를 반환함.
        /// </summary>
        private static Text CreateButtonTextChild(GameObject target)
        {
            GameObject textObj = new GameObject(ButtonTextChildName, typeof(RectTransform));
            textObj.transform.SetParent(target.transform, false);

            RectTransform rt = (RectTransform)textObj.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Text text = textObj.AddComponent<Text>();
            text.raycastTarget = false;
            return text;
        }

        /// <summary>
        /// 버튼의 클릭 이벤트 리스너를 초기화하고 재설정함.
        /// </summary>
        protected virtual void ConfigureButtonListener(GameObject target, string buttonName, string buttonSound)
        {
            if (!target.TryGetComponent(out Button btn))
            {
                btn = target.AddComponent<Button>();

                // SetImage 등으로 표시용 Graphic(raycastTarget 꺼짐)을 먼저 붙인 오브젝트를 버튼으로 바꾸는 경우,
                // 그 Graphic이 레이캐스트를 받지 않으면 버튼이 클릭되지 않으므로 켬.
                if (target.TryGetComponent(out Graphic graphic))
                {
                    graphic.raycastTarget = true;
                }
            }

            btn.onClick.RemoveAllListeners();

            (string buttonName, string buttonSound) key = (buttonName, buttonSound);
            if (!_buttonActions.TryGetValue(key, out UnityEngine.Events.UnityAction action))
            {
                action = () => OnButtonClicked(buttonName, buttonSound);
                _buttonActions.Add(key, action);
            }

            btn.onClick.AddListener(action);
        }

        /// <summary>
        /// 버튼 클릭 시 호출되는 공통 콜백 로직.
        /// buttonSound가 설정돼 있고 SoundManager가 씬에 존재하면 해당 키의 효과음을 재생함.
        /// SoundManager는 선택 매니저라 씬에 없을 수 있으므로 null 방어함.
        /// </summary>
        protected virtual void OnButtonClicked(string buttonName, string buttonSound)
        {
            if (_logger != null) _logger.ZLogInformation($"[UIManager] Button Clicked: {buttonName}");

            if (!string.IsNullOrEmpty(buttonSound) && _soundManager)
            {
                _soundManager.PlaySFX(buttonSound);
            }
        }

        /// <summary>
        /// 대상에 RawImage·MediaPlayer·MediaRawImage를 붙이고(이미 있으면 그대로 씀) setting.fileName 영상을 열어 재생함.
        /// 경로는 StreamingAssets 기준 상대 경로이고, 소리는 setting.volume으로 재생기가 직접 냄. 반복하지 않음.
        /// 그림은 setting.size(RectTransform)에 맞춰 늘려 보이므로(비율을 맞추지 않음) size를 영상 비율과 같게 둘 것.
        /// 첫 그림 전이나 열지 못했을 때는 빈 기본 텍스처(Texture2D.blackTexture)로 RawImage(버튼이면 클릭)를 켜 둠.
        /// </summary>
        public virtual void SetVideo(GameObject target, VideoSetting setting)
        {
            if (!target)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] Target GameObject is null. Cannot set video: {(setting != null ? setting.name : "(no setting)")}");
                return;
            }

            if (setting == null)
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] VideoSetting is null. Cannot set video on: {target.name}");
                return;
            }

            target.name = setting.name;

            if (!TryGetOrAddGraphic(target, IsInteractive(target), out RawImage rawImage)) return;
            if (!target.TryGetComponent(out MediaPlayer player))
            {
                player = target.AddComponent<MediaPlayer>();
                if (_mediaPlayerLogger != null || _soundManager) player.Construct(_mediaPlayerLogger, _soundManager);
            }

            if (!target.TryGetComponent(out MediaRawImage display))
            {
                display = target.AddComponent<MediaRawImage>();
                // 첫 그림 전·열기 실패 때 RawImage가 꺼지면 버튼 대상이 클릭을 받지 못하므로 빈 기본 텍스처로 켜 둠.
                display.DefaultTexture = Texture2D.blackTexture;
            }

            display.Player = player;

            ApplyTransform(rawImage.rectTransform, setting);

            OpenVideoAsync(player, setting, this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// Settings.json의 useHardwareDecoding에 맞춰 영상을 엶. 설정을 이미 읽었거나 설정 제공자가 없으면 부른 자리에서 바로 열고,
        /// 아직 읽는 중이면 끝날 때까지 기다렸다가 엶(그동안 호출자가 재생기에 넣은 반복·음량은 열 때 옵션 값으로 바뀜).
        /// </summary>
        protected virtual async UniTaskVoid OpenVideoAsync(MediaPlayer player, VideoSetting setting, CancellationToken cancellationToken)
        {
            bool useHardwareDecoding = _useHardwareDecoding;
            if (_settingsProvider != null && !_isSettingsLoaded)
            {
                try
                {
                    Settings settings = await _settingsProvider.GetAsync(cancellationToken);
                    useHardwareDecoding = settings != null && settings.useHardwareDecoding;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // 설정 제공자가 먼저 정리돼 읽기가 취소됨: 하드웨어 디코딩 없이 엶.
                }
                catch (ObjectDisposedException)
                {
                    // 읽기를 시작하기 전에 정리된 설정 제공자: 하드웨어 디코딩 없이 엶.
                }

                // 기다리는 동안 대상이 파괴됐으면 열지 않음.
                if (!player) return;
            }

            MediaOpenOptions options = new MediaOpenOptions
            {
                Volume = Mathf.Clamp01(setting.volume),
                AutoPlay = true,
                HardwareDecoding = useHardwareDecoding,
            };
            player.OpenAsync(setting.fileName, options, cancellationToken).Forget();
        }

        #endregion

        #region Helper Methods

        /// <summary>
        /// 대상에 이미 있는 T를 쓰고, 없으면 새로 붙여 raycastTarget을 정함. 다른 Graphic(Image·Text 등)이 이미 있으면
        /// 한 오브젝트에 Graphic을 둘 둘 수 없어 AddComponent가 null을 돌려주므로, 붙이지 않고 경고를 남긴 뒤 false를 돌려줌.
        /// 이미 있던 컴포넌트의 raycastTarget은 프로젝트가 정한 값이라 바꾸지 않음.
        /// </summary>
        protected virtual bool TryGetOrAddGraphic<T>(GameObject target, bool raycastTarget, out T graphic) where T : Graphic
        {
            // TextMeshProUGUI는 꺼진 오브젝트에 붙이면 켜질 때 Awake에서 글자 크기가 지정되지 않았을 경우 raycastTarget을
            // TMP 설정값으로 다시 덮어씀. 그 경우는 TMP Settings의 Enable Raycast Target을 따름.
            if (target.TryGetComponent(out graphic)) return true;

            if (target.TryGetComponent(out Graphic other))
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] {target.name} already has {other.GetType().Name}; cannot add {typeof(T).Name}. Put it on a child object.");
                return false;
            }

            graphic = target.AddComponent<T>();
            graphic.raycastTarget = raycastTarget;
            return true;
        }

        /// <summary>
        /// 대상이 클릭을 받는 UI(Button 등 Selectable)인지 확인함. 새로 붙이는 Graphic은 이때만 raycastTarget을 켜서,
        /// 입력을 받지 않는 이미지·글자가 아래 버튼의 클릭을 가로채거나 레이캐스트 검사 비용을 늘리지 않게 함.
        /// </summary>
        private static bool IsInteractive(GameObject target)
        {
            return target.TryGetComponent(out Selectable _);
        }

        /// <summary>
        /// 비동기 이미지 로드 완료 후 컴포넌트에 할당함.
        /// </summary>
        protected virtual async UniTaskVoid ApplySpriteAsync(Image img, string sourceImage, CancellationToken cancellationToken, bool compress = false)
        {
            // 같은 Image에 연달아 요청하면 마지막 요청만 적용함. 먼저 요청한 그림이 늦게 읽혀 나중 그림을 덮어쓰지 않게 함
            _latestSpriteSources[img] = sourceImage;
            try
            {
                Sprite sprite = await LoadSpriteAsync(sourceImage, cancellationToken, compress);
                if (sprite && img && IsLatestSpriteRequest(img, sourceImage))
                {
                    img.sprite = sprite;
                }
            }
            finally
            {
                if (IsLatestSpriteRequest(img, sourceImage)) _latestSpriteSources.Remove(img);
            }
        }

        protected virtual bool IsLatestSpriteRequest(Image img, string sourceImage)
        {
            return _latestSpriteSources.TryGetValue(img, out string latest) && string.Equals(latest, sourceImage, StringComparison.Ordinal);
        }

        /// <summary>
        /// 텍스트 컴포넌트의 텍스트, 크기, 정렬 및 폰트를 설정함.
        /// fontSize가 0 이하면 미지정으로 보고 기존 글자 크기를 유지함(JSON에서 빠지면 0이 되어 글자가 사라지는 것을 막기 위함).
        /// </summary>
        protected virtual void ApplyTextSettings(Text txt, TextSetting setting)
        {
            if (!txt || setting == null) return;

            txt.text = setting.text;
            if (setting.fontSize > 0) txt.fontSize = setting.fontSize;
            txt.color = setting.fontColor;
            txt.alignment = setting.alignment;
            // false면 프리팹에 정해 둔 글자 모양을 그대로 둠
            if (setting.isBold)
            {
                bool isItalic = txt.fontStyle == FontStyle.Italic || txt.fontStyle == FontStyle.BoldAndItalic;
                txt.fontStyle = isItalic ? FontStyle.BoldAndItalic : FontStyle.Bold;
            }

            AssignOrQueueFont(txt, setting.fontName);
        }

        /// <summary>
        /// TMP_Text 컴포넌트의 텍스트, 크기, 정렬 및 폰트를 설정함.
        /// fontSize가 0 이하면 미지정으로 보고 기존 글자 크기를 유지함(JSON에서 빠지면 0이 되어 글자가 사라지는 것을 막기 위함).
        /// </summary>
        protected virtual void ApplyTMPTextSettings(TMP_Text txt, TextSetting setting)
        {
            if (!txt || setting == null) return;

            txt.text = setting.text;
            if (setting.fontSize > 0) txt.fontSize = setting.fontSize;
            txt.color = setting.fontColor;
            txt.alignment = ConvertTextAlignment(setting.alignment);
            if (setting.isBold) txt.fontStyle |= FontStyles.Bold;

            AssignOrQueueTMPFont(txt, setting.fontName);
        }

        /// <summary>
        /// uGUI의 TextAnchor 값을 TextMeshPro의 TextAlignmentOptions로 변환함.
        /// </summary>
        private static TextAlignmentOptions ConvertTextAlignment(TextAnchor anchor)
        {
            return anchor switch
            {
                TextAnchor.UpperLeft => TextAlignmentOptions.TopLeft,
                TextAnchor.UpperCenter => TextAlignmentOptions.Top,
                TextAnchor.UpperRight => TextAlignmentOptions.TopRight,
                TextAnchor.MiddleLeft => TextAlignmentOptions.Left,
                TextAnchor.MiddleCenter => TextAlignmentOptions.Center,
                TextAnchor.MiddleRight => TextAlignmentOptions.Right,
                TextAnchor.LowerLeft => TextAlignmentOptions.BottomLeft,
                TextAnchor.LowerCenter => TextAlignmentOptions.Bottom,
                TextAnchor.LowerRight => TextAlignmentOptions.BottomRight,
                _ => TextAlignmentOptions.Center
            };
        }

        /// <summary>
        /// 로드된 폰트가 있으면 즉시 적용하고, 없다면 대기열에 등록함.
        /// </summary>
        protected virtual void AssignOrQueueFont(Text txt, string fontName)
        {
            // 키가 TMP 폰트로 로드됐으면 기다려도 적용되지 않으므로 대기열에 넣지 않고 알림
            if (!string.IsNullOrEmpty(fontName) && _loadedTMPFonts.ContainsKey(fontName))
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] Font key {fontName} is a TMP font asset and cannot be applied to a legacy Text: {txt.name}");
                return;
            }

            AssignOrQueueFontGeneric(txt, fontName, _loadedFonts, _pendingLabels, (t, f) => t.font = f);
        }

        /// <summary>
        /// 로드된 TMP 폰트가 있으면 즉시 적용하고, 없다면 대기열에 등록함.
        /// </summary>
        protected virtual void AssignOrQueueTMPFont(TMP_Text txt, string fontName)
        {
            if (!string.IsNullOrEmpty(fontName) && _loadedFonts.ContainsKey(fontName))
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] Font key {fontName} is a legacy Font and cannot be applied to a TMP text: {txt.name}");
                return;
            }

            AssignOrQueueFontGeneric(txt, fontName, _loadedTMPFonts, _pendingTMPLabels, (t, f) => t.font = f);
        }

        /// <summary>
        /// 폰트가 이미 로드되어 있으면 적용하고, 아니면 로드 완료까지 대기열에 넣음.
        /// </summary>
        protected virtual void AssignOrQueueFontGeneric<TComponent, TFontAsset>(
            TComponent component,
            string fontName,
            Dictionary<string, TFontAsset> loadedFonts,
            Dictionary<string, HashSet<TComponent>> pendingDict,
            Action<TComponent, TFontAsset> assignAction) where TComponent : Component
        {
            if (string.IsNullOrEmpty(fontName)) return;

            if (loadedFonts.TryGetValue(fontName, out TFontAsset fontAsset))
            {
                assignAction(component, fontAsset);
                return;
            }

            QueuePendingGeneric(component, fontName, pendingDict);
        }

        /// <summary>
        /// 비동기 로딩 중인 폰트를 대기하는 리스트에 텍스트 컴포넌트를 추가함.
        /// </summary>
        protected virtual void QueuePendingGeneric<TComponent>(
            TComponent component,
            string fontName,
            Dictionary<string, HashSet<TComponent>> pendingDict) where TComponent : Component
        {
            // 설정 로드가 끝나기 전에는 키의 유효성을 판단할 수 없음.
            // 여기서 걸러내면 이후 폰트가 로드되어도 ApplyPendingFonts가 이 텍스트를 찾지 못해
            // 폰트가 영구히 적용되지 않으므로, 로드 전에는 무조건 대기열에 등록하고
            // 유효성 판정은 DiscardUnknownPendingFonts로 미룸.
            if (_isSettingsLoaded && !_fontAddresses.ContainsKey(fontName))
            {
                if (_logger != null)
                    _logger.ZLogWarning($"[UIManager] Unknown font key: {fontName}");
                return;
            }

            if (!pendingDict.TryGetValue(fontName, out HashSet<TComponent> set))
            {
                set = new HashSet<TComponent>();
                pendingDict[fontName] = set;
            }

            set.Add(component);
        }

        /// <summary>
        /// UI 요소의 기본 RectTransform 속성을 적용함.
        /// </summary>
        protected virtual void ApplyTransform(RectTransform rt, UISettingBase setting)
        {
            if (!rt) return;

            rt.anchoredPosition = setting.position;
            rt.sizeDelta = setting.size;
            rt.localEulerAngles = setting.rotation;
            rt.localScale = setting.scale;
        }

        /// <summary>
        /// StreamingAssets에서 이미지 파일을 비동기로 읽어와 Sprite로 변환함.
        /// 메모리 최적화를 위해 이미 로드된 이미지는 캐싱하여 재사용함.
        /// </summary>
        protected virtual async UniTask<Sprite> LoadSpriteAsync(string fileName, CancellationToken cancellationToken, bool compress = false)
        {
            if (string.IsNullOrEmpty(fileName)) return null;

            string path = Path.Combine(Application.streamingAssetsPath, fileName).Replace("\\", "/");
            string cacheKey = compress ? ZString.Concat(path, "#compressed") : path;

            if (_cachedSprites.TryGetValue(cacheKey, out Sprite cachedSprite))
            {
                return cachedSprite;
            }

            // 동일 이미지의 로드가 이미 진행 중이면 새 I/O를 발생시키지 않고 그 결과를 함께 기다림.
            if (_activeSpriteLoads.TryGetValue(cacheKey, out Task<Sprite> ongoingLoad))
            {
                return await ongoingLoad;
            }

            Task<Sprite> loadTask = DecodeSpriteAsync(path, cacheKey, cancellationToken, compress).AsTask();
            _activeSpriteLoads[cacheKey] = loadTask;

            try
            {
                return await loadTask;
            }
            finally
            {
                // 예외나 취소로 끝나도 반드시 제거함. 남겨두면 실패한 태스크가 계속 재사용됨.
                _activeSpriteLoads.Remove(cacheKey);
            }
        }

        /// <summary>
        /// 디코딩된 텍스처로 스프라이트를 만듦. compress면 압축한 뒤 CPU 사본을 놓음.
        /// 압축은 메인 스레드에서 해 큰 이미지면 프레임을 멈출 수 있으므로 프로파일러에 따로 보이도록 마커로 감쌈.
        /// </summary>
        private static Sprite CreateSprite(Texture2D texture, bool compress)
        {
            using (CreateSpriteMarker.Auto())
            {
                if (compress)
                {
                    texture.Compress(false);
                    texture.Apply(false, true);
                }

                return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            }
        }

        /// <summary>
        /// 텍스처 읽기와 스프라이트 생성을 수행함. 캐시/중복 방지는 호출자가 담당하며,
        /// 캐시 키도 호출자가 계산한 것을 그대로 받아 중복 문자열 생성을 피함.
        /// </summary>
        protected virtual async UniTask<Sprite> DecodeSpriteAsync(string path, string cacheKey, CancellationToken cancellationToken, bool compress = false)
        {
            try
            {
                // 압축하려면 CPU 사본이 있어야 하므로 그때만 읽을 수 있는 텍스처로 받음.
                Texture2D texture = await LoadTextureAsync(path, compress, cancellationToken);
                if (!texture) return null;

                Sprite newSprite = CreateSprite(texture, compress);
                _cachedSprites[cacheKey] = newSprite;
                return newSprite;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception e)
            {
                if (_logger != null)
                    _logger.ZLogError($"[UIManager] Exception loading sprite: {path}, Error: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// 이미지 파일(PNG·JPG)을 텍스처로 읽어 옴. 파일 읽기와 디코딩은 Unity의 작업 스레드가 해서 큰 이미지도 메인 스레드를 오래 멈추지 않음.
        /// 파일이 없거나 이미지로 풀 수 없으면 로그를 남기고 null. path는 로컬 경로 또는 URL(Android의 StreamingAssets).
        /// </summary>
        protected virtual async UniTask<Texture2D> LoadTextureAsync(string path, bool isReadable, CancellationToken cancellationToken)
        {
            bool isUrl = path.Contains("://");
            if (!isUrl && !File.Exists(path))
            {
                if (_logger != null) _logger.ZLogWarning($"[UIManager] Image not found: {path}");
                return null;
            }

            // UnityWebRequest는 file URL의 서버 이름을 버려 네트워크 공유(//server/share)를 읽지 못하고, 이스케이프해도 %나 +가 든 이름을 잘못 풂. 그때만 메인 스레드에서 풂.
            if (!isUrl && (path.StartsWith("//", StringComparison.Ordinal) || path.Contains("%") || path.Contains("+")))
            {
                byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                Texture2D fileTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (fileTexture.LoadImage(bytes, !isReadable)) return fileTexture;

                DestroyUtil.SafeDestroy(fileTexture);
                if (_logger != null) _logger.ZLogError($"[UIManager] Failed to decode image data: {path}");
                return null;
            }

            // 경로의 공백·한글·# 를 이스케이프함(그대로 붙이면 # 뒤가 잘림).
            string url = isUrl ? path : new Uri(path).AbsoluteUri;
            using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(url))
            {
                try
                {
                    // ToUniTask는 result가 Success가 아니면 결과를 반환하는 대신
                    // UnityWebRequestException을 던지므로, 실패는 예외로 잡아 처리한다.
                    await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);
                }
                catch (UnityWebRequestException e)
                {
                    if (_logger == null) return null;
                    if (e.Result == UnityWebRequest.Result.DataProcessingError) _logger.ZLogError($"[UIManager] Failed to decode image data: {path} / {e.Error}");
                    else _logger.ZLogWarning($"[UIManager] Failed to load image: {path} / {e.Error}");
                    return null;
                }

                return RemoveMipmaps(DownloadHandlerTexture.GetContent(request), isReadable);
            }
        }

        /// <summary>
        /// 원본 크기 그림만 밉맵 없는 새 텍스처로 옮기고 받은 텍스처는 파괴함. DownloadHandlerTexture는 늘 밉맵을 만들어(끄는 옵션 없음)
        /// 메모리를 3분의 1 더 쓰고, 줄여 보이는 UI가 작은 밉맵으로 그려져 흐려짐.
        /// </summary>
        private static Texture2D RemoveMipmaps(Texture2D source, bool isReadable)
        {
            if (!source) return null;

            Texture2D texture = new Texture2D(source.width, source.height, source.format, false, false, true);
            // Graphics.CopyTexture는 Quality의 밉맵 제한이 켜져 있으면 실패하므로 CPU 사본에서 옮김(걸리는 시간은 같음).
            texture.SetPixelData(source.GetPixelData<byte>(0), 0);
            texture.Apply(false, !isReadable);
            DestroyUtil.SafeDestroy(source);
            return texture;
        }

        #endregion

        /// <summary>
        /// 캐시된 모든 스프라이트와 텍스처를 VRAM에서 해제함.
        /// <para>
        /// 주의: SoundManager의 오디오 캐시와 마찬가지로 용량 초과 시 자동 축출(LRU)을 적용하지 않음.
        /// 스프라이트는 화면에 표시 중인 Image가 직접 참조하고 있으므로, 사용 중인 항목을
        /// 임의로 파괴하면 해당 UI가 렌더링되지 않는 더 심각한 문제가 발생하기 때문임.
        /// 따라서 캐시 해제 시점은 씬 전환 등 안전한 지점에서 호출자가 명시적으로 결정해야 함.
        /// </para>
        /// </summary>
        public virtual void ClearSpriteCache()
        {
            // 동적으로 생성한 텍스처와 스프라이트를 VRAM에서 완전 삭제하여 누수 방지
            foreach (Sprite sprite in _cachedSprites.Values)
            {
                if (sprite)
                {
                    DestroyUtil.SafeDestroy(sprite.texture);
                    DestroyUtil.SafeDestroy(sprite);
                }
            }

            _cachedSprites.Clear();
        }

        /// <summary>
        /// 유니티 생명주기 종료 시 Addressables 및 동적 텍스처 메모리를 해제함.
        /// </summary>
        protected virtual void OnDestroy()
        {
            SingletonGuard<UIManager>.Release(_isOriginal);
            if (!_isOriginal) return;

            foreach (AsyncOperationHandle handle in _fontHandles)
            {
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }

            _fontHandles.Clear();
            _loadedFonts.Clear();
            _loadedTMPFonts.Clear();
            _pendingLabels.Clear();
            _pendingTMPLabels.Clear();
            _fontAddresses.Clear();
            _activeSpriteLoads.Clear();

            ClearSpriteCache();
        }
    }
}