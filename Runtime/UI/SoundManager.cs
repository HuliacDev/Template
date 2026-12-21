using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Text;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Microsoft.Extensions.Logging;
using R3;
using UnityEngine;
using UnityEngine.Networking;
using VContainer;
using HuliacDev.Data;
using HuliacDev.Utils;
using ZLogger;

namespace HuliacDev.UI
{
    /// <summary>
    /// Settings.json의 sounds[]를 키로 틀어 주는 매니저. BGM은 하나를 반복 재생하고, 효과음(PlaySFX)은 겹쳐 틂.
    /// <para>
    /// 소리는 카테고리(soundCategories[], 늘 있는 BGM·SFX·Video와 프로젝트가 더한 이름)로 묶임. 카테고리마다 볼륨과 출력 장치를 정하며,
    /// 카테고리마다 자식 오브젝트의 AudioSource로 틀고 Windows 기본 장치가 아닌 장치를 고른 카테고리는 AudioOutputRouter로 그 장치에 보냄.
    /// 최종 볼륨은 sounds[].volume × 카테고리 volume × masterVolume(Settings.json) × SetBGMVolume·SetSFXVolume × SetMasterVolume.
    /// </para>
    /// <para>
    /// 영상 재생기(MediaPlayer)처럼 이 매니저 밖에서 소리를 내는 재생기는 GetCategoryOutput으로 카테고리 볼륨·출력 장치를 받고,
    /// OutputChanged로 바뀐 때를 알림받음.
    /// </para>
    /// </summary>
    public class SoundManager : MonoBehaviour
    {
        /// <summary>BGM을 반복 재생하는 자식 오브젝트 이름. 카테고리 효과음 자식은 카테고리 이름을 씀.</summary>
        internal const string BgmLoopObjectName = "BGM Loop";

        // 카테고리 이름(대소문자 무시) → 효과음 출력
        private readonly Dictionary<string, SoundOutput> _outputs = new Dictionary<string, SoundOutput>(StringComparer.OrdinalIgnoreCase);
        // 없는 카테고리 경고를 이름마다 한 번만 남기려고 기억함
        private readonly HashSet<string> _warnedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Subject<Unit> _outputChanged = new Subject<Unit>();
        private SoundOutput _bgmOutput;
        private SoundOutput _sfxOutput;
        private SoundOutput _videoOutput;
        private AudioSource _bgmSource;

        private CancellationTokenSource _bgmFadeCts;
        private string _currentBGMKey;

        private readonly Dictionary<string, SoundSetting> _soundSettings = new Dictionary<string, SoundSetting>();
        private readonly Dictionary<string, AudioClip> _clipCache = new Dictionary<string, AudioClip>();

        // 진행 중인 로드를 공유하는 소스로 UniTask 대신 Task를 사용함.
        // UniTask는 완료 전에 여러 소비자가 await하면 continuation이 중복 등록되어
        // InvalidOperationException("Already continuation registered")이 발생함.
        // Task는 다중 awaiter를 기본 지원함. (AppSettingsProvider와 동일한 이유)
        private readonly Dictionary<string, Task<AudioClip>> _activeDownloads =
            new Dictionary<string, Task<AudioClip>>();

        private ILogger<SoundManager> _logger;
        private AppSettingsProvider _settingsProvider;

        private float _masterVolume = 1.0f;
        private float _bgmVolume = 1.0f;
        private float _sfxVolume = 1.0f;
        // Settings.json의 masterVolume. 프로젝트가 바꾸는 _masterVolume과 따로 곱함
        private float _settingsMasterVolume = 1.0f;

        // StopSFX가 불린 횟수. 클립 로드를 기다리던 SFX 요청이 그 사이 정지됐는지 판정하는 데 씀.
        private int _sfxStopCount;

        private bool _isOriginal;
        private bool _isMuted;

        // 설정 로드 완료 여부. 재생 요청이 무시됐을 때 "아직 로드 전"인지 "없는 키"인지 구분하는 데 씀.
        private bool _isSettingsLoaded;
        // 카테고리 설정을 적용했는지. 적용 전에는 프로젝트가 더한 카테고리가 아직 없으므로 없는 카테고리 경고를 남기지 않음.
        private bool _isCategoryApplied;

        public float MasterVolume => _masterVolume;
        public float BGMVolume => _bgmVolume;
        public float SFXVolume => _sfxVolume;
        public bool IsMuted => _isMuted;

        /// <summary>
        /// GetCategoryOutput 결과가 바뀔 수 있을 때 알림: 카테고리 설정을 적용한 뒤(볼륨·출력 장치), SetMasterVolume, SetMute.
        /// </summary>
        public Observable<Unit> OutputChanged => _outputChanged;

        /// <summary>
        /// VContainer 의존성 주입.
        /// ZLogger 및 설정 제공자 할당.
        /// </summary>
        [Inject]
        public virtual void Construct(ILogger<SoundManager> logger, AppSettingsProvider settingsProvider)
        {
            _logger = logger;
            _settingsProvider = settingsProvider;
        }

        /// <summary>
        /// 씬 전환 시 사운드 끊김을 방지하고 오디오 소스를 구성함.
        /// 중복 생성 시 기존 인스턴스를 유지하고 새로 생성된 객체를 파괴함.
        /// </summary>
        protected virtual void Awake()
        {
            if (SingletonGuard<SoundManager>.CheckDuplicate(this, out _isOriginal))
            {
                return;
            }

            InitSources();
        }

        /// <summary>
        /// 설정을 로드함. 의존성 주입은 Awake 이후에 완료되므로 Start에서 호출함.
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
                    _logger.ZLogError($"[SoundManager] AppSettingsProvider was not injected. Check that RegisterComponentInHierarchy<SoundManager>() is registered on the LifetimeScope.");
                }
                else
                {
                    Debug.LogError("[SoundManager] Dependencies were not injected. Check that RegisterComponentInHierarchy<SoundManager>() is registered on the LifetimeScope.");
                }
                return;
            }

            LoadSoundSettingsAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// BGM 반복 재생 소스와 BGM·SFX·Video 카테고리의 효과음 소스를 자식 오브젝트에 만듦. 출력 장치를 카테고리마다 다르게 보내려면
        /// 필터(AudioOutputRouter)가 소스 하나에만 걸려야 하므로 소스마다 오브젝트를 나눔. 다른 카테고리는 설정을 읽은 뒤 만듦.
        /// </summary>
        protected virtual void InitSources()
        {
            _bgmSource = CreateSource(BgmLoopObjectName, true);
            _bgmOutput = GetOrCreateOutput(SoundCategorySetting.Bgm);
            _sfxOutput = GetOrCreateOutput(SoundCategorySetting.Sfx);
            _videoOutput = GetOrCreateOutput(SoundCategorySetting.Video);
        }

        /// <summary>
        /// 이름이 name인 자식 오브젝트에 AudioSource를 만듦.
        /// </summary>
        protected virtual AudioSource CreateSource(string objectName, bool loop)
        {
            GameObject child = new GameObject(objectName);
            child.transform.SetParent(transform, false);

            AudioSource source = child.AddComponent<AudioSource>();
            source.loop = loop;
            source.playOnAwake = false;
            source.mute = _isMuted;
            return source;
        }

        /// <summary>
        /// 카테고리의 효과음 출력을 찾고, 없으면 자식 오브젝트와 AudioSource를 만들어 더함.
        /// </summary>
        private SoundOutput GetOrCreateOutput(string category)
        {
            if (_outputs.TryGetValue(category, out SoundOutput output)) return output;

            output = new SoundOutput(CreateSource(category, false));
            _outputs.Add(category, output);
            return output;
        }

        /// <summary>
        /// JSON 설정 파일에서 사운드 데이터를 비동기로 읽어와 딕셔너리에 캐싱함.
        /// Android 등 URL 기반 플랫폼 지원을 위해 비동기로 동작함.
        /// </summary>
        protected virtual async UniTaskVoid LoadSoundSettingsAsync(CancellationToken cancellationToken)
        {
            try
            {
                Settings settings = await _settingsProvider.GetAsync(cancellationToken);

                if (settings?.sounds != null)
                {
                    foreach (SoundSetting s in settings.sounds)
                    {
                        if (s == null || string.IsNullOrEmpty(s.key))
                        {
                            if (_logger != null) _logger.ZLogWarning($"[SoundManager] A sounds entry in Settings.json has no key; skipped.");
                            continue;
                        }

                        if (_soundSettings.ContainsKey(s.key))
                        {
                            if (_logger != null) _logger.ZLogWarning($"[SoundManager] Duplicate sound key in Settings.json; the first entry is used: {s.key}");
                            continue;
                        }

                        _soundSettings.Add(s.key, s);
                    }
                }

                if (settings != null)
                {
                    ApplyCategorySettings(settings);
                }

                _isSettingsLoaded = true;
            }
            catch (OperationCanceledException)
            {
                // 오브젝트 파괴로 인한 정상적인 취소
            }
        }

        /// <summary>
        /// Settings.json의 masterVolume과 카테고리(볼륨, 출력 장치)를 적용함. 카테고리마다 효과음 출력을 만들고,
        /// 장치를 고른 카테고리는 BGM 반복 소스(BGM 카테고리)와 효과음 소스를 그 장치로 보냄.
        /// 설정을 읽은 뒤 한 번 불림. 테스트는 Settings.json 없이 직접 부름.
        /// </summary>
        internal void ApplyCategorySettings(Settings settings)
        {
            _settingsMasterVolume = Mathf.Clamp01(settings.masterVolume);

            List<string> skipped = new List<string>();
            SoundCategorySetting[] categories = SoundCategorySetting.WithBuiltIns(settings.soundCategories, skipped);
            if (_logger != null)
            {
                for (int i = 0; i < skipped.Count; i++)
                {
                    _logger.ZLogWarning($"[SoundManager] A soundCategories entry in Settings.json has no name or a duplicate name; skipped: {skipped[i]}");
                }
            }

            IReadOnlyList<AudioOutputDevice> devices = null;
            for (int i = 0; i < categories.Length; i++)
            {
                SoundCategorySetting category = categories[i];
                SoundOutput output = GetOrCreateOutput(category.name);
                output.Volume = Mathf.Clamp01(category.volume);
                output.DeviceId = null;

                if (!category.HasDevice) continue;

                if (devices == null && AudioOutputDevices.IsSupported)
                {
                    devices = AudioOutputDevices.GetDevices();
                }

                if (!TryResolveDevice(category, devices, out string deviceId, out string deviceName)) continue;

                output.DeviceId = deviceId;
                bool isRouted = RouteSource(output.Source, deviceId);
                if (output == _bgmOutput)
                {
                    isRouted &= RouteSource(_bgmSource, deviceId);
                }

                if (isRouted && _logger != null) _logger.ZLogInformation($"[SoundManager] Sound category {category.name} plays on: {deviceName}");
            }

            _isCategoryApplied = true;
            UpdateAudioSourceVolumes();
            _outputChanged.OnNext(Unit.Default);
        }

        /// <summary>
        /// 카테고리가 고른 장치를 목록에서 찾아 보낼 장치 ID를 정함. ID가 같은 장치, 없으면 이름이 같은 장치를 씀.
        /// 둘 다 없을 때 ID가 있으면 그 장치가 연결될 때까지 기다리도록 그 ID를 쓰고, 이름만 있으면 기본 장치로 내도록 false를 돌려줌.
        /// 장치를 고를 수 없는 환경(Windows가 아니거나 DLL을 쓸 수 없음)도 기본 장치로 냄.
        /// </summary>
        protected virtual bool TryResolveDevice(SoundCategorySetting category, IReadOnlyList<AudioOutputDevice> devices, out string deviceId, out string deviceName)
        {
            deviceId = null;
            deviceName = null;

            if (!AudioOutputDevices.IsSupported)
            {
                if (_logger != null) _logger.ZLogWarning($"[SoundManager] Cannot choose the output device of sound category {category.name} ({AudioOutputNative.UnavailableReason}); it plays on the default device.");
                return false;
            }

            int index = AudioOutputDevices.FindIndex(devices, category.deviceId, category.deviceName);
            if (index >= 0)
            {
                deviceId = devices[index].Id;
                deviceName = devices[index].Name;
                if (!string.IsNullOrEmpty(category.deviceId) && !string.Equals(deviceId, category.deviceId, StringComparison.OrdinalIgnoreCase) && _logger != null)
                {
                    _logger.ZLogWarning($"[SoundManager] Output device of sound category {category.name} was not found by ID, so the device with the same name is used: {deviceName}. Choose it again in the options panel to save the new ID.");
                }

                return true;
            }

            if (!string.IsNullOrEmpty(category.deviceId))
            {
                deviceId = category.deviceId;
                deviceName = ZString.Concat(category.deviceName, " (not connected)");
                if (_logger != null) _logger.ZLogWarning($"[SoundManager] Output device of sound category {category.name} is not connected: {category.deviceName} ({category.deviceId}). The category is silent until the device is connected.");
                return true;
            }

            if (_logger != null) _logger.ZLogWarning($"[SoundManager] No output device named {category.deviceName} for sound category {category.name}; it plays on the default device.");
            return false;
        }

        /// <summary>
        /// AudioSource 소리를 deviceId 장치로 보내는 필터를 붙임. 출력을 만들지 못하면 경고한 뒤 기본 장치로 내며 false를 돌려줌
        /// (실패한 필터는 소리를 그대로 통과시키므로 떼지 않고 다음에 다시 씀).
        /// </summary>
        protected virtual bool RouteSource(AudioSource source, string deviceId)
        {
            if (!source.TryGetComponent(out AudioOutputRouter router))
            {
                router = source.gameObject.AddComponent<AudioOutputRouter>();
            }

            if (router.Route(deviceId)) return true;

            if (_logger != null) _logger.ZLogWarning($"[SoundManager] Could not open the output for {source.name}; it plays on the default device.");
            return false;
        }

        #region Public Methods (Play / Stop / Fade)

        /// <summary>
        /// 마스터 볼륨을 설정함 (0.0 ~ 1.0).
        /// </summary>
        public virtual void SetMasterVolume(float volume)
        {
            _masterVolume = Mathf.Clamp01(volume);
            UpdateAudioSourceVolumes();
            _outputChanged.OnNext(Unit.Default);
        }

        /// <summary>
        /// BGM 볼륨을 설정함 (0.0 ~ 1.0).
        /// </summary>
        public virtual void SetBGMVolume(float volume)
        {
            _bgmVolume = Mathf.Clamp01(volume);
            UpdateAudioSourceVolumes();
        }

        /// <summary>
        /// SFX 볼륨을 설정함 (0.0 ~ 1.0).
        /// </summary>
        public virtual void SetSFXVolume(float volume)
        {
            _sfxVolume = Mathf.Clamp01(volume);
        }

        /// <summary>
        /// 음소거 여부를 설정함.
        /// </summary>
        public virtual void SetMute(bool mute)
        {
            _isMuted = mute;
            UpdateAudioSourceVolumes();
            _outputChanged.OnNext(Unit.Default);
        }

        /// <summary>
        /// 음소거 상태를 토글함.
        /// </summary>
        public virtual void ToggleMute()
        {
            SetMute(!_isMuted);
        }

        /// <summary>
        /// 마스터/BGM 볼륨을 BGM 소스에, 음소거 설정을 모든 소스에 반영함. 효과음 볼륨은 재생 시점(PlayOneShot)에 적용됨.
        /// </summary>
        protected virtual void UpdateAudioSourceVolumes()
        {
            if (_bgmSource)
            {
                _bgmSource.mute = _isMuted;

                // DOTween 페이드(FadeOutBGM 등) 진행 중에는 볼륨 직접 할당을 스킵하여 충돌 및 볼륨 튐 방지
                if (_bgmFadeCts == null && !DOTween.IsTweening(_bgmSource))
                {
                    if (!string.IsNullOrEmpty(_currentBGMKey) && _soundSettings.TryGetValue(_currentBGMKey, out SoundSetting setting))
                    {
                        _bgmSource.volume = setting.volume * BgmGain;
                    }
                    else
                    {
                        _bgmSource.volume = BgmGain;
                    }
                }
            }

            foreach (SoundOutput output in _outputs.Values)
            {
                if (output.Source) output.Source.mute = _isMuted;
            }
        }

        /// <summary>BGM에 곱하는 볼륨(sounds[].volume 제외): BGM 카테고리 × Settings.json masterVolume × SetBGMVolume × SetMasterVolume.</summary>
        private float BgmGain => _bgmOutput.Volume * _settingsMasterVolume * _bgmVolume * _masterVolume;

        /// <summary>
        /// PlaySFX가 쓸 효과음 출력. 카테고리를 정하지 않았으면 SFX, 없는 카테고리면 이름마다 한 번 경고를 남기고 SFX.
        /// </summary>
        private SoundOutput GetSfxOutput(SoundSetting setting)
        {
            if (string.IsNullOrEmpty(setting.category)) return _sfxOutput;
            if (_outputs.TryGetValue(setting.category, out SoundOutput output)) return output;

            if (_warnedCategories.Add(setting.category) && _logger != null)
            {
                _logger.ZLogWarning($"[SoundManager] Unknown sound category {setting.category} (sound {setting.key}); played as SFX. Add it to soundCategories in Settings.json.");
            }

            return _sfxOutput;
        }

        /// <summary>
        /// 이 매니저 밖에서 소리를 내는 재생기(MediaPlayer 등)가 카테고리 소리에 곱할 볼륨과 보낼 출력 장치를 받음.
        /// gain은 카테고리 volume × masterVolume(Settings.json) × SetMasterVolume이고 음소거면 0. deviceId는 고른 장치의 ID이며 Windows 기본 장치면 null.
        /// 없는 카테고리면 이름마다 한 번 경고를 남기고 Video 카테고리를 씀. 설정을 읽기 전에는 카테고리 볼륨 1·기본 장치이고, 읽은 뒤 OutputChanged로 알림.
        /// </summary>
        public virtual void GetCategoryOutput(string category, out float gain, out string deviceId)
        {
            SoundOutput output = _videoOutput;
            if (!string.IsNullOrEmpty(category) && !_outputs.TryGetValue(category, out output))
            {
                output = _videoOutput;
                if (_isCategoryApplied && _warnedCategories.Add(category) && _logger != null)
                {
                    _logger.ZLogWarning($"[SoundManager] Unknown sound category {category}; played as Video. Add it to soundCategories in Settings.json.");
                }
            }

            if (output == null)
            {
                // Awake 전이거나 중복으로 파괴될 인스턴스(소스를 만들지 않음): 카테고리 볼륨 1·기본 장치
                gain = _isMuted ? 0f : _settingsMasterVolume * _masterVolume;
                deviceId = null;
                return;
            }

            gain = _isMuted ? 0f : output.Volume * _settingsMasterVolume * _masterVolume;
            deviceId = output.DeviceId;
        }

        /// <summary>
        /// 카테고리의 효과음 AudioSource. 테스트에서 소스를 확인하는 데 씀. 없는 카테고리면 null.
        /// </summary>
        internal AudioSource GetCategorySource(string category)
        {
            return _outputs.TryGetValue(category, out SoundOutput output) ? output.Source : null;
        }

        /// <summary>BGM을 반복 재생하는 AudioSource. 테스트에서 소스를 확인하는 데 씀.</summary>
        internal AudioSource BgmSource => _bgmSource;

        /// <summary>
        /// 지정된 키의 배경음을 비동기로 재생함.
        /// 진행 중인 페이드 효과가 있다면 강제 취소하여 오작동을 방지함.
        /// </summary>
        public virtual void PlayBGM(string key)
        {
            if (!TryGetSoundSetting(key, nameof(PlayBGM), out SoundSetting setting)) return;

            _currentBGMKey = key;
            CancelFadeRoutine();
            LoadAndPlayAsync(setting, _bgmOutput, true, this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// 지정된 키의 효과음을 비동기로 재생함. sounds[].category의 카테고리(정하지 않았으면 SFX) 볼륨과 출력 장치로 틂.
        /// </summary>
        public virtual void PlaySFX(string key)
        {
            if (!TryGetSoundSetting(key, nameof(PlaySFX), out SoundSetting setting)) return;

            LoadAndPlayAsync(setting, GetSfxOutput(setting), false, this.GetCancellationTokenOnDestroy(), _sfxStopCount).Forget();
        }

        /// <summary>
        /// 지정된 키의 오디오 클립을 미리 읽어 캐시에 넣어, 이후 PlayBGM·PlaySFX가 읽기를 기다리지 않고 바로 재생되게 함.
        /// 설정 로드 전에 호출되면 로드가 끝날 때까지 기다리며, 클립이 캐시에 있으면 true, 없는 키이거나 읽기에 실패하면 false를 반환함.
        /// 오브젝트가 꺼져 있어 설정 로드가 시작되지 않으면 토큰이 취소될 때까지 기다리므로 호출하는 쪽의 파괴 토큰을 넘김.
        /// </summary>
        public virtual async UniTask<bool> PreloadAsync(string key, CancellationToken cancellationToken = default)
        {
            // 캐시에 있으면 기다림 없이 끝나므로, 어느 경로로 끝나든 취소가 먼저 전달되게 시작할 때 확인함.
            cancellationToken.ThrowIfCancellationRequested();
            CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();

            // 부팅 직후(GameManagerBase.OnSettingsLoaded 등)에는 아직 사운드 목록을 채우기 전일 수 있음.
            // 같은 AppSettingsProvider를 기다려도 어느 쪽이 먼저 이어질지 정해져 있지 않으므로 목록이 채워질 때까지 기다림.
            if (!_isSettingsLoaded && _settingsProvider != null)
            {
                using (CancellationTokenSource linkedCts =
                       CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, destroyToken))
                {
                    await UniTask.WaitUntil(() => _isSettingsLoaded, cancellationToken: linkedCts.Token);
                }
            }

            if (!TryGetSoundSetting(key, nameof(PreloadAsync), out SoundSetting setting)) return false;

            if (_clipCache.ContainsKey(setting.key)) return true;

            // 읽기는 같은 키를 요청한 PlaySFX 등과 공유되므로 호출자 토큰으로 취소하지 않음.
            // 호출자가 취소하면 기다림만 끝내고, 읽기는 이어져 캐시에 들어감.
            AudioClip clip = await DownloadAndCacheClipAsync(setting, destroyToken)
                .AttachExternalCancellation(cancellationToken);

            // 실패 원인은 ExecuteDownloadAsync가 이미 로그로 남김.
            if (!clip) return false;

            return true;
        }

        /// <summary>
        /// 키에 해당하는 사운드 설정을 찾고, 없으면 설정 미로드와 미등록 키를 구분해 경고를 남김.
        /// </summary>
        protected virtual bool TryGetSoundSetting(string key, string caller, out SoundSetting setting)
        {
            if (!string.IsNullOrEmpty(key) && _soundSettings.TryGetValue(key, out setting))
            {
                return true;
            }

            setting = null;

            if (_logger != null)
            {
                if (!_isSettingsLoaded)
                {
                    _logger.ZLogWarning($"[SoundManager] Sound settings are not loaded yet. Ignored {caller}: {key}");
                }
                else
                {
                    _logger.ZLogWarning($"[SoundManager] Unknown sound key. Ignored {caller}: {key}");
                }
            }

            return false;
        }

        /// <summary>
        /// 재생 중인 배경음을 즉시 정지하고 진행 중인 연출을 취소함.
        /// </summary>
        public virtual void StopBGM()
        {
            _currentBGMKey = null;
            CancelFadeRoutine();
            if (_bgmSource) _bgmSource.Stop();
        }

        /// <summary>
        /// 재생 중인 효과음을 모든 카테고리에서 즉시 정지함.
        /// </summary>
        public virtual void StopSFX()
        {
            // 클립 로드를 기다리던 요청도 무효로 만듦. 그대로 두면 정지한 뒤에 로드가 끝난 효과음이 재생됨.
            _sfxStopCount++;
            foreach (SoundOutput output in _outputs.Values)
            {
                if (output.Source) output.Source.Stop();
            }
        }

        /// <summary>
        /// 배경음을 지정된 시간에 걸쳐 서서히 줄인 후 정지함.
        /// 이전 페이드 토큰을 파기하고 새로운 비동기 사이클을 시작함.
        /// </summary>
        public virtual void FadeOutBGM(float duration)
        {
            // 재생 중이 아니어도 키는 먼저 지움. 첫 로드가 진행 중일 때 호출되면 재생 중인 BGM이 없어
            // 아래 가드에서 반환되는데, 키가 남아 있으면 로드 완료 후 LoadAndPlayAsync가 재생해 버림.
            _currentBGMKey = null;

            if (!_bgmSource || !_bgmSource.isPlaying) return;

            CancelFadeRoutine();
            _bgmFadeCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());

            // 토큰 자체가 아닌 CTS 객체를 넘겨 완료 후 자체 파기하도록 구성
            FadeOutAsync(duration, _bgmFadeCts).Forget();
        }

        /// <summary>
        /// 캐시된 모든 오디오 클립의 메모리를 강제 해제함.
        /// <para>
        /// 주의: 용량 초과 시 자동 축출(LRU)을 적용하지 않음. 캐시에 담기는 키는
        /// Settings.json의 sounds[] 목록으로 이미 상한이 정해져 있어 무한히 증가하지 않으며,
        /// 재생 중인 AudioClip을 임의로 파괴하면 소리가 끊기는 더 심각한 문제가 발생하기 때문임.
        /// (AudioSource.clip이 참조 중인 클립을 Destroy하면 재생이 중단됨)
        /// 따라서 해제 시점은 씬 전환 등 안전한 지점에서 호출자가 명시적으로 결정해야 함.
        /// UIManager.ClearSpriteCache()도 동일한 이유로 같은 방식을 따름.
        /// </para>
        /// </summary>
        public virtual void ClearCache()
        {
            foreach (AudioClip clip in _clipCache.Values)
            {
                DestroyUtil.SafeDestroy(clip);
            }

            _clipCache.Clear();
            if (_logger != null) _logger.ZLogInformation($"[SoundManager] Audio cache cleared.");
        }

        #endregion

        #region Internal Async Methods

        /// <summary>
        /// 기존 페이드아웃 비동기 루프를 안전하게 강제 취소하고 리소스를 해제함.
        /// Cancel()은 트윈 Kill을 거쳐 FadeOutAsync의 finally까지 동기로 실행하므로, 필드를 먼저 비워 그 finally가
        /// 같은 CTS를 해제하지 않게 하고 여기서 한 번만 해제함(순서를 바꾸면 필드가 null이 된 뒤 Dispose를 불러 예외가 남).
        /// </summary>
        protected virtual void CancelFadeRoutine()
        {
            CancellationTokenSource cts = _bgmFadeCts;
            if (cts == null) return;

            _bgmFadeCts = null;
            cts.Cancel();
            cts.Dispose();
        }

        /// <summary>
        /// DOTween 트윈으로 볼륨을 줄이는 페이드아웃 핵심 로직.
        /// </summary>
        protected virtual async UniTaskVoid FadeOutAsync(float duration, CancellationTokenSource cts)
        {
            if (duration <= 0f) duration = 0.01f;

            try
            {
                // SetUpdate(true): Time.timeScale이 0이면 deltaTime 기반 루프는 페이드가
                // 끝나지 않고 BGM이 줄어들다 만 상태로 멈춤. 사운드 연출은 게임 시간과
                // 무관해야 하므로 독립 업데이트로 실행함.
                //
                // KillAndCancelAwait: 취소 시 트윈을 즉시 제거하고 OperationCanceledException을
                // 던져, 기존 수동 루프와 동일한 취소 처리 흐름(catch 블록)을 유지함.
                await _bgmSource.DOFade(0f, duration)
                    .SetEase(Ease.Linear)
                    .SetUpdate(true)
                    .ToUniTask(TweenCancelBehaviour.KillAndCancelAwait, cts.Token);

                // 이 페이드가 여전히 '현재 요청'일 때만 정지함. 현재 구현에서는 트윈 완료
                // continuation이 동기 실행되어 이 사이에 PlayBGM이 끼어들 수 없지만,
                // 그 안전성은 UniTask/DOTween 내부 스케줄링에 대한 암묵적 가정임.
                // 라이브러리 변경으로 continuation이 지연 실행되면 완료된 이전 페이드가
                // 새로 시작된 BGM을 정지시킬 수 있으므로, 불변식을 코드로 명시함.
                if (_bgmFadeCts != cts || cts.IsCancellationRequested)
                {
                    return;
                }

                _bgmSource.Stop();
            }
            catch (OperationCanceledException)
            {
                if (_logger != null) _logger.ZLogInformation($"[SoundManager] BGM fade transition canceled.");
            }
            finally
            {
                // 페이드가 자연 완료되거나 예외가 발생해도 할당된 토큰 소스를 무조건 메모리에서 해제함.
                if (_bgmFadeCts == cts)
                {
                    _bgmFadeCts.Dispose();
                    _bgmFadeCts = null;
                }
            }
        }

        /// <summary>
        /// 오디오 클립을 비동기로 로드하고 조건에 맞춰 오디오 소스에 할당함.
        /// sfxStopCountAtRequest는 SFX 요청만 넘기는 요청 시점의 StopSFX 호출 횟수이며, BGM 요청에서는 쓰지 않음.
        /// </summary>
        private async UniTaskVoid LoadAndPlayAsync(SoundSetting setting, SoundOutput output, bool isBGM,
            CancellationToken cancellationToken, int sfxStopCountAtRequest = 0)
        {
            AudioClip targetClip = null;

            if (_clipCache.TryGetValue(setting.key, out AudioClip cachedClip))
            {
                targetClip = cachedClip;
            }
            else
            {
                targetClip = await DownloadAndCacheClipAsync(setting, cancellationToken);
            }

            if (!targetClip)
            {
                if (_logger != null) _logger.ZLogWarning($"[SoundManager] targetClip is null. Cannot play sound.");
                return;
            }

            // 다운로드를 기다리는 사이 StopBGM/FadeOutBGM/다른 PlayBGM이 호출됐으면 이 요청은 이미
            // 무효임. 그대로 재생하면 정지한 BGM이 되살아나거나 새로 고른 BGM을 덮어씀.
            if (isBGM && _currentBGMKey != setting.key)
            {
                if (_logger != null) _logger.ZLogInformation($"[SoundManager] BGM request superseded while loading; skipped: {setting.key}");
                return;
            }

            // 효과음도 같음. 로드를 기다리는 사이 StopSFX가 호출됐으면 정지 전에 들어온 요청이므로 재생하지 않음.
            // 캐시에 있던 클립은 기다리지 않고 바로 재생되므로 이 판정에 걸리지 않음.
            if (!isBGM && _sfxStopCount != sfxStopCountAtRequest)
            {
                if (_logger != null) _logger.ZLogInformation($"[SoundManager] SFX request stopped while loading; skipped: {setting.key}");
                return;
            }

            ApplyClipToSource(targetClip, setting, output, isBGM);
        }

        /// <summary>
        /// StreamingAssets에서 오디오 클립을 비동기로 다운로드하고 캐시에 저장함.
        /// 메인 스레드에서 여러 호출이 동일한 파일을 동시에 요청하면 진행 중인 로드를 공유해 중복 로드를 방지함.
        /// </summary>
        protected virtual async UniTask<AudioClip> DownloadAndCacheClipAsync(SoundSetting setting,
            CancellationToken cancellationToken)
        {
            // 이미 동일한 파일의 다운로드가 진행 중이라면, 새로운 I/O를 발생시키지 않고 기존 작업의 완료를 함께 대기함.
            if (_activeDownloads.TryGetValue(setting.key, out Task<AudioClip> ongoingTask))
            {
                return await ongoingTask;
            }

            // 새로운 다운로드 태스크를 생성하여 추적 딕셔너리에 등록함.
            Task<AudioClip> downloadTask = ExecuteDownloadAsync(setting, cancellationToken).AsTask();
            _activeDownloads[setting.key] = downloadTask;

            try
            {
                return await downloadTask;
            }
            finally
            {
                // 예외나 취소로 끝나도 반드시 제거해야 함.
                // 남겨두면 이후 요청이 실패한 태스크를 계속 재사용하게 됨.
                _activeDownloads.Remove(setting.key);
            }
        }

        /// <summary>
        /// 실제 UnityWebRequest를 통한 파일 I/O 및 오디오 클립 추출을 수행함.
        /// </summary>
        protected virtual async UniTask<AudioClip> ExecuteDownloadAsync(SoundSetting setting, CancellationToken cancellationToken)
        {
            string path = Path.Combine(Application.streamingAssetsPath, setting.clipPath).Replace("\\", "/");
            // Android에서는 streamingAssetsPath가 이미 URL이므로 로컬 경로일 때만 file:// 접두어를 붙임.
            string uri = path.Contains("://") ? path : ZString.Concat("file://", path);

            using (UnityWebRequest www = UnityWebRequestMultimedia.GetAudioClip(uri, GetAudioType(path)))
            {
                try
                {
                    // ToUniTask는 www.result가 Success가 아니면 결과를 반환하는 대신
                    // UnityWebRequestException을 던지므로, 실패는 예외로 잡아 로그를 남김.
                    await www.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);

                    AudioClip clip = DownloadHandlerAudioClip.GetContent(www);

                    if (!clip)
                    {
                        if (_logger != null) _logger.ZLogWarning($"[SoundManager] Downloaded clip is null.");
                        return null;
                    }

                    clip.name = setting.key;

                    if (!_clipCache.ContainsKey(setting.key))
                    {
                        _clipCache.Add(setting.key, clip);
                    }

                    return clip;
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
                catch (UnityWebRequestException e)
                {
                    if (_logger != null) _logger.ZLogError($"[SoundManager] Failed to load sound: {path} / {e.Error}");
                    return null;
                }
            }
        }

        /// <summary>
        /// 오디오 클립을 오디오 소스(BGM이면 반복 소스, 아니면 카테고리 효과음 소스)에 할당하고 재생함.
        /// </summary>
        private void ApplyClipToSource(AudioClip clip, SoundSetting setting, SoundOutput output, bool isBGM)
        {
            AudioSource source = isBGM ? _bgmSource : output.Source;
            if (!source)
            {
                if (_logger != null) _logger.ZLogWarning($"[SoundManager] source is null. Cannot apply clip.");
                return;
            }

            source.mute = _isMuted;

            if (isBGM)
            {
                PlayBGMClip(clip, setting, source);
            }
            else
            {
                float finalVolume = setting.volume * output.Volume * _settingsMasterVolume * _sfxVolume * _masterVolume;
                source.PlayOneShot(clip, finalVolume);
            }
        }

        /// <summary>
        /// 볼륨 설정에 맞춰 BGM 클립을 교체하거나, 같은 클립이 재생 중이면 볼륨만 갱신하고 이어서 재생함.
        /// </summary>
        protected virtual void PlayBGMClip(AudioClip clip, SoundSetting setting, AudioSource source)
        {
            float finalVolume = setting.volume * BgmGain;
            source.mute = _isMuted;

            if (source.clip == clip && source.isPlaying)
            {
                source.volume = finalVolume;
                return;
            }

            source.clip = clip;
            source.volume = finalVolume;
            source.Play();
        }

        /// <summary>
        /// 파일 확장자 문자열을 분석하여 유니티 내장 오디오 타입 포맷으로 변환함.
        /// </summary>
        protected virtual AudioType GetAudioType(string path)
        {
            string ext = Path.GetExtension(path).ToLower();
            return ext switch
            {
                ".wav" => AudioType.WAV,
                ".mp3" => AudioType.MPEG,
                ".ogg" => AudioType.OGGVORBIS,
                _ => AudioType.UNKNOWN
            };
        }

        #endregion

        /// <summary>
        /// 진행 중인 페이드를 취소하고 오디오 캐시를 해제함.
        /// </summary>
        protected virtual void OnDestroy()
        {
            SingletonGuard<SoundManager>.Release(_isOriginal);
            _outputChanged.OnCompleted();
            _outputChanged.Dispose();
            if (!_isOriginal) return;

            CancelFadeRoutine();
            ClearCache();
        }

        /// <summary>
        /// 카테고리 하나의 효과음 출력: 효과음 AudioSource, 카테고리 볼륨, 출력 장치.
        /// </summary>
        private sealed class SoundOutput
        {
            public readonly AudioSource Source;
            // 고른 출력 장치의 ID. Windows 기본 장치면 null
            public string DeviceId;
            public float Volume = 1.0f;

            /// <summary>
            /// 효과음 AudioSource로 구성함.
            /// </summary>
            public SoundOutput(AudioSource source)
            {
                Source = source;
            }
        }
    }
}