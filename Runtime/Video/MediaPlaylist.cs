using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HuliacDev.Data;
using HuliacDev.UI;
using Microsoft.Extensions.Logging;
using R3;
using UnityEngine;
using VContainer;
using ZLogger;

namespace HuliacDev.Video
{
    /// <summary>
    /// 영상 여러 개를 차례로(반복 가능) 재생하고, 바뀔 때 크로스페이드하는 컴포넌트. 그림은 Output(RenderTexture)에 그림.
    /// <para>
    /// 자식으로 MediaPlayer 두 개를 만들어 번갈아 씀. 지금 영상을 재생하는 동안 다음 영상을 첫 그림에서 멈춘 채 열어 두었다가,
    /// 끝나기 CrossfadeSeconds 전에(0이면 끝나는 순간) 재생하며 그림과 소리를 섞어 넘어가므로 바뀌는 곳에서 멈칫하지 않음.
    /// 영상 하나를 반복할 때도 같은 방식이라, 반복 지점의 멈칫 없이 이어짐.
    /// </para>
    /// </summary>
    public class MediaPlaylist : MonoBehaviour
    {
        private const string ShaderResourcePath = "HuliacDev/MediaCrossfade";
        // Unity VideoPlayer 백엔드는 텍스처 내용이 새 그림 알림보다 늦게 바뀔 수 있어 그 뒤로도 이만큼 더 그림(초).
        private const float UnityExtraCopySeconds = 0.2f;

        private static readonly int NextTexId = Shader.PropertyToID("_NextTex");
        private static readonly int BlendId = Shader.PropertyToID("_Blend");
        private static readonly int FlipId = Shader.PropertyToID("_Flip");

        [Tooltip("그릴 RenderTexture. 비우면 지금 영상 크기로 만들어 Output으로 내줌.")]
        [SerializeField] private RenderTexture targetTexture;

        [Tooltip("다음 영상으로 넘어갈 때 그림과 소리를 섞는 시간(초). 0이면 끝나는 순간 바로 바꿈.")]
        [SerializeField, Min(0f)] private float crossfadeSeconds = 0.5f;

        [Tooltip("소리 카테고리(Settings.json의 soundCategories). SoundManager가 있으면 이 카테고리의 볼륨과 출력 장치를 따름. 비우면 따르지 않음.")]
        [SerializeField] private string soundCategory = SoundCategorySetting.Video;

        private readonly MediaPlayer[] _players = new MediaPlayer[2];
        private readonly Subject<int> _itemStarted = new Subject<int>();
        private readonly Subject<Unit> _finished = new Subject<Unit>();
        private ILogger<MediaPlaylist> _logger;
        private ILogger<MediaPlayer> _playerLogger;
        private SoundManager _soundManager;
        private string[] _paths;
        private MediaOpenOptions _options;
        private CancellationTokenSource _cts;
        private Material _material;
        private RenderTexture _ownedTexture;
        private float _blend;
        private float _extraCopySeconds;
        private int _active;
        private int _currentItem = -1;
        private int _copiedUpdateCount = -1;
        private bool _isPlaying;
        private bool _isFading;
        private bool _isLooping;
        private bool _isDestroyed;

        /// <summary>
        /// VContainer 의존성 주입. 로거와 씬에 있으면 SoundManager를 받아 자식 재생기에도 넘김. 주입 없이 만든 재생 목록도 로그·카테고리 없이 동작함.
        /// </summary>
        [Inject]
        public virtual void Construct(ILogger<MediaPlaylist> logger, ILogger<MediaPlayer> playerLogger, IObjectResolver resolver)
        {
            Construct(logger, playerLogger, resolver.ResolveOrDefault<SoundManager>());
        }

        /// <summary>
        /// 주입 없이 만든 재생 목록에 로거와 SoundManager를 넣고 자식 재생기에도 넘김(없으면 생략. null 리터럴은 주입용 오버로드와 겹쳐 컴파일되지 않음).
        /// </summary>
        public virtual void Construct(ILogger<MediaPlaylist> logger, ILogger<MediaPlayer> playerLogger, SoundManager soundManager = null)
        {
            _logger = logger;
            _playerLogger = playerLogger;
            _soundManager = soundManager;
            for (int i = 0; i < _players.Length; i++)
            {
                if (_players[i]) _players[i].Construct(playerLogger, soundManager);
            }
        }

        /// <summary>
        /// 소리 카테고리(기본 Video). 두 자식 재생기의 MediaPlayer.SoundCategory로 넘김. 바꾸면 재생 중인 영상에도 바로 적용됨.
        /// </summary>
        public string SoundCategory
        {
            get => soundCategory;
            set
            {
                soundCategory = value;
                for (int i = 0; i < _players.Length; i++)
                {
                    if (_players[i]) _players[i].SoundCategory = value;
                }
            }
        }

        /// <summary>
        /// 다음 영상으로 넘어갈 때 섞는 시간(초). 바꾸면 다음 전환부터 적용됨.
        /// </summary>
        public float CrossfadeSeconds
        {
            get => crossfadeSeconds;
            set => crossfadeSeconds = Mathf.Max(0f, value);
        }

        /// <summary>
        /// 영상을 그리는 RenderTexture. targetTexture를 비웠으면 첫 그림이 올라온 뒤에 생기고(그전에는 null),
        /// 크기가 다른 영상으로 넘어가면 새로 만들어지므로 쓰는 쪽이 매번 다시 읽어야 함.
        /// </summary>
        public RenderTexture Output => targetTexture ? targetTexture : _ownedTexture;

        /// <summary>
        /// 영상이 재생을 시작할 때 그 항목 번호(paths 안의 순서)를 알림. 반복하면 같은 번호가 다시 옴.
        /// </summary>
        public Observable<int> ItemStarted => _itemStarted;

        /// <summary>
        /// 반복하지 않는 목록의 마지막 영상이 끝나면 알림. 반복 목록도 재생 중에 열 수 있는 항목이 하나도 남지 않으면 지금 영상이 끝날 때 알림.
        /// </summary>
        public Observable<Unit> Finished => _finished;

        /// <summary>
        /// 지금 화면의 주인인 항목 번호. 크로스페이드 중에는 끝나 가는 쪽. 재생하지 않으면 -1.
        /// </summary>
        public int CurrentIndex => _isPlaying ? _currentItem : -1;

        /// <summary>
        /// 지금 화면의 주인인 재생기(크로스페이드 중에는 끝나 가는 쪽). 재생하지 않으면 null.
        /// </summary>
        public MediaPlayer CurrentPlayer => _isPlaying ? _players[_active] : null;

        /// <summary>
        /// 목록을 재생 중인지(마지막 영상이 끝났거나 Stop하면 false).
        /// </summary>
        public bool IsPlaying => _isPlaying;

        /// <summary>
        /// 두 영상을 섞는 중인지.
        /// </summary>
        public bool IsFading => _isFading;

        /// <summary>
        /// paths 를 차례로 재생함. 첫 영상(열 수 있는 첫 항목)이 열려 재생을 시작하면 true, 하나도 열지 못하거나 취소되면 false.
        /// <para>
        /// 경로는 MediaPlayer.OpenAsync와 같음(상대 경로는 StreamingAssets 기준). 열지 못한 항목은 경고를 남기고 건너뜀.
        /// options의 Backend·Volume·Muted·OpenTimeoutSeconds·HardwareDecoding만 쓰고, Loop·AutoPlay·AudioSource는 쓰지 않음(재생기마다 소리를 직접 냄).
        /// loop가 true면 끝에서 처음으로 돌아가 계속 재생함. 재생 중이던 목록은 먼저 멈춤.
        /// </para>
        /// </summary>
        public virtual async UniTask<bool> PlayAsync(IReadOnlyList<string> paths, MediaOpenOptions options, bool loop, CancellationToken cancellationToken)
        {
            Stop();
            if (_isDestroyed || paths == null || paths.Count == 0 || cancellationToken.IsCancellationRequested) return false;

            _paths = new string[paths.Count];
            for (int i = 0; i < _paths.Length; i++) _paths[i] = paths[i];
            _options = CopyOptions(options);
            _isLooping = loop;
            CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, destroyCancellationToken);
            _cts = cts;
            CancellationToken token = cts.Token;
            EnsurePlayers();

            int first = await OpenItemAsync(_players[0], 0, false, token);
            // 기다리는 동안 Stop·다시 재생했으면 그쪽 상태를 건드리지 않음.
            if (_cts != cts) return false;
            if (!this)
            {
                // 켜진 적 없이 파괴돼 OnDestroy가 불리지 않았음. 파괴될 때처럼 정리함.
                DestroyCore();
                return false;
            }

            if (token.IsCancellationRequested || first < 0)
            {
                if (!token.IsCancellationRequested && _logger != null) _logger.ZLogWarning($"[MediaPlaylist] No playable item in the list ({_paths.Length} items).");
                Stop();
                return false;
            }

            _active = 0;
            _currentItem = first;
            _blend = 0f;
            _copiedUpdateCount = -1;
            _isPlaying = true;
            _players[0].Volume = _options.Volume;
            _players[0].Play();
            _itemStarted.OnNext(first);
            // 알림 구독자가 Stop·다시 재생했거나 토큰을 취소했으면 이 흐름은 여기서 끝남.
            if (_cts != cts || token.IsCancellationRequested)
            {
                if (_cts == cts) Stop();
                return false;
            }

            RunAsync(cts).Forget();
            return true;
        }

        /// <summary>
        /// 재생을 멈추고 두 재생기를 닫음. Output에는 마지막 그림이 남음.
        /// </summary>
        public virtual void Stop()
        {
            if (_cts != null)
            {
                // 필드를 먼저 비움. Cancel 안에서 이어지는 코드가 이 필드를 다시 만져도 두 번 해제하지 않게 함
                CancellationTokenSource cts = _cts;
                _cts = null;
                cts.Cancel();
                cts.Dispose();
            }

            _isPlaying = false;
            _isFading = false;
            _currentItem = -1;
            for (int i = 0; i < _players.Length; i++)
            {
                if (_players[i]) _players[i].Close();
            }
        }

        /// <summary>
        /// 재생 중이면 지금 그림(크로스페이드 중이면 섞은 그림)을 Output에 그림. 새 그림이 올라왔거나 섞는 중일 때만 그림.
        /// </summary>
        protected virtual void LateUpdate()
        {
            if (!_isPlaying) return;

            MediaPlayer current = _players[_active];
            Texture source = current.Texture;
            if (!source) return;

            int updateCount = current.TextureUpdateCount;
            if (updateCount != _copiedUpdateCount)
            {
                _extraCopySeconds = current.ActiveBackend == MediaBackendKind.UnityVideo ? UnityExtraCopySeconds : 0f;
            }
            else if (_extraCopySeconds > 0f)
            {
                _extraCopySeconds -= Time.unscaledDeltaTime;
            }
            else if (!_isFading)
            {
                return;
            }

            RenderTexture destination = GetDestination(source.width, source.height);
            if (!destination || !EnsureMaterial()) return;

            MediaPlayer next = _players[1 - _active];
            Texture nextSource = _isFading ? next.Texture : null;
            bool hasNext = nextSource;
            _copiedUpdateCount = updateCount;
            _material.SetTexture(NextTexId, hasNext ? nextSource : source);
            _material.SetFloat(BlendId, hasNext ? _blend : 0f);
            _material.SetVector(FlipId, new Vector4(current.TextureLayout.FlipY ? 1f : 0f, hasNext && next.TextureLayout.FlipY ? 1f : 0f, 0f, 0f));
            Graphics.Blit(source, destination, _material);
        }

        /// <summary>
        /// 재생을 멈추고 만든 텍스처·재질과 알림 스트림을 정리함.
        /// </summary>
        protected virtual void OnDestroy()
        {
            DestroyCore();
        }

        /// <summary>
        /// 파괴될 때의 정리. 켜진 적 없이 파괴되면 OnDestroy가 불리지 않으므로 여는 중이던 PlayAsync가 대신 부름.
        /// </summary>
        protected virtual void DestroyCore()
        {
            if (_isDestroyed) return;

            _isDestroyed = true;
            try
            {
                Stop();
            }
            finally
            {
                ReleaseOwnedTexture();
                if (_material) Destroy(_material);
                _itemStarted.Dispose();
                _finished.Dispose();
            }
        }

        /// <summary>
        /// 다음 영상을 미리 열어 두고, 지금 영상이 끝나 갈 때 섞으며 넘어가기를 목록이 끝날 때까지 되풀이함.
        /// 호출자 토큰이 취소돼 끝나면 Stop과 같이 정리함(Stop·다시 재생·파괴로 끝난 경우는 이미 정리됨).
        /// </summary>
        protected virtual async UniTaskVoid RunAsync(CancellationTokenSource cts)
        {
            CancellationToken token = cts.Token;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    MediaPlayer current = _players[_active];
                    MediaPlayer next = _players[1 - _active];
                    int nextItem = await OpenItemAsync(next, _currentItem + 1, _isLooping, token);
                    if (token.IsCancellationRequested) return;

                    float fade = crossfadeSeconds;
                    if (nextItem >= 0 && fade <= 0f)
                    {
                        // 섞지 않으면 지금 영상이 끝나는 순간 바로 바꿈(반복 지점의 멈칫을 없앰).
                        await SwitchAtEndAsync(current, next, nextItem, token);
                        if (token.IsCancellationRequested) return;

                        current.Close();
                        continue;
                    }

                    await WaitForSwitchPointAsync(current, nextItem >= 0, fade, token);
                    if (nextItem < 0)
                    {
                        // 반복하지 않는 목록의 마지막 영상이 끝남. 마지막 그림은 Output과 재생기에 남겨 둠.
                        if (_isLooping && _logger != null) _logger.ZLogWarning($"[MediaPlaylist] No playable item left in the looping list ({_paths.Length} items).");
                        _isPlaying = false;
                        _finished.OnNext(Unit.Default);
                        return;
                    }

                    await CrossfadeAsync(current, next, nextItem, fade, token);
                    if (token.IsCancellationRequested) return;

                    current.Close();
                }
            }
            catch (OperationCanceledException)
            {
                // Stop·파괴·다시 재생·호출자 토큰 취소로 끝남. 정리는 finally에서 함.
            }
            finally
            {
                if (_cts == cts && token.IsCancellationRequested && !_isDestroyed) Stop();
            }
        }

        /// <summary>
        /// 지금 영상이 넘어갈 때가 될 때까지 기다림. 다음 영상이 있으면 남은 시간이 섞는 시간 이하가 되거나 끝났을 때, 없으면 끝났을 때.
        /// </summary>
        protected virtual async UniTask WaitForSwitchPointAsync(MediaPlayer current, bool hasNext, float fade, CancellationToken token)
        {
            while (true)
            {
                MediaState state = current.State.CurrentValue;
                if (IsEnded(state)) return;

                if (hasNext && fade > 0f && state == MediaState.Playing)
                {
                    double remaining = current.Info.Duration - current.CurrentTime;
                    if (remaining <= fade) return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }

        /// <summary>
        /// 다음 영상을 재생하고 섞는 시간 동안 그림과 소리를 넘긴 뒤, 다음 영상을 지금 영상으로 바꿈.
        /// </summary>
        protected virtual async UniTask CrossfadeAsync(MediaPlayer current, MediaPlayer next, int nextItem, float duration, CancellationToken token)
        {
            float volume = _options.Volume;
            next.Volume = 0f;
            next.Play();
            _itemStarted.OnNext(nextItem);
            if (token.IsCancellationRequested) return;

            _isFading = true;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                _blend = elapsed / duration;
                current.Volume = volume * (1f - _blend);
                next.Volume = volume * _blend;
                await UniTask.Yield(PlayerLoopTiming.Update, token);
                elapsed += Time.unscaledDeltaTime;
            }

            next.Volume = volume;

            _isFading = false;
            _blend = 0f;
            BecomeCurrent(nextItem);
        }

        /// <summary>
        /// 섞지 않고 넘어감. 지금 영상의 상태가 끝남(오류·닫힘 포함)으로 바뀌는 순간(그 재생기의 Update 안)에 다음 영상을 재생하고
        /// 화면 주인을 바꾸므로, 같은 프레임의 LateUpdate가 새 영상의 첫 그림을 그림. 폴링하면 끝남을 한 프레임 늦게 봐 마지막 그림이 더 오래 보임.
        /// </summary>
        protected virtual async UniTask SwitchAtEndAsync(MediaPlayer current, MediaPlayer next, int nextItem, CancellationToken token)
        {
            bool isSwitched = false;
            // 상태 구독은 지금 값부터 받으므로, 이미 끝나 있으면 바로 바꿈.
            using (current.State.Subscribe(state =>
                   {
                       if (isSwitched || !IsEnded(state) || token.IsCancellationRequested) return;

                       isSwitched = true;
                       next.Volume = _options.Volume;
                       next.Play();
                       // 알림보다 먼저 바꿔 둠. 알림 구독자가 Stop·다시 재생해도 그쪽이 상태를 새로 씀.
                       BecomeCurrent(nextItem);
                       _itemStarted.OnNext(nextItem);
                   }))
            {
                await UniTask.WaitUntil(() => isSwitched, PlayerLoopTiming.Update, token);
            }
        }

        /// <summary>
        /// 다음 재생기를 화면 주인으로 바꿈. 다음 LateUpdate가 새 영상 그림을 그리게 함.
        /// </summary>
        protected virtual void BecomeCurrent(int nextItem)
        {
            _active = 1 - _active;
            _currentItem = nextItem;
            _copiedUpdateCount = -1;
        }

        /// <summary>
        /// 영상이 끝난 것으로 볼 상태인지(오류·닫힘은 재생 중 파일 오류 등으로 보고 넘어감).
        /// </summary>
        private static bool IsEnded(MediaState state)
        {
            return state == MediaState.Finished || state == MediaState.Error || state == MediaState.Closed;
        }

        /// <summary>
        /// start 항목부터 열 수 있는 첫 항목을 player로 열어(첫 그림에서 멈춤) 그 번호를 돌려줌. wrap이면 끝에서 처음으로 돌아가 찾음.
        /// 열 수 있는 항목이 없거나 취소되면 -1.
        /// </summary>
        protected virtual async UniTask<int> OpenItemAsync(MediaPlayer player, int start, bool wrap, CancellationToken token)
        {
            for (int attempt = 0; attempt < _paths.Length; attempt++)
            {
                int index = start + attempt;
                if (index >= _paths.Length)
                {
                    if (!wrap) return -1;
                    index %= _paths.Length;
                }

                bool isOpened = await player.OpenAsync(_paths[index], CopyOptions(_options), token);
                // 켜진 적 없이 파괴되면 토큰이 취소되지 않을 수 있어 재생기도 확인함.
                if (token.IsCancellationRequested || !player) return -1;
                if (isOpened) return index;

                if (_logger != null) _logger.ZLogWarning($"[MediaPlaylist] Skipping item {index} ({_paths[index]}): {player.LastError}");
            }

            return -1;
        }

        /// <summary>
        /// 자식 재생기 두 개를 만듦(이미 있으면 그대로).
        /// </summary>
        protected virtual void EnsurePlayers()
        {
            for (int i = 0; i < _players.Length; i++)
            {
                if (_players[i]) continue;

                GameObject go = new GameObject(i == 0 ? "MediaPlaylistPlayerA" : "MediaPlaylistPlayerB");
                go.transform.SetParent(transform, false);
                MediaPlayer player = go.AddComponent<MediaPlayer>();
                player.SoundCategory = soundCategory;
                if (_playerLogger != null || _soundManager) player.Construct(_playerLogger, _soundManager);
                _players[i] = player;
            }
        }

        /// <summary>
        /// 섞기 셰이더로 재질을 만듦. 셰이더가 없으면 false.
        /// </summary>
        protected virtual bool EnsureMaterial()
        {
            if (_material) return true;

            Shader shader = Resources.Load<Shader>(ShaderResourcePath);
            if (!shader)
            {
                if (_logger != null) _logger.ZLogError($"[MediaPlaylist] Shader not found: Resources/{ShaderResourcePath}");
                return false;
            }

            _material = new Material(shader);
            _material.name = "MediaPlaylistCrossfade";
            return true;
        }

        /// <summary>
        /// 그릴 RenderTexture를 돌려줌. 연결한 것이 없으면 지금 영상 크기로 만들고, 섞는 중이 아닐 때 크기가 바뀌면 다시 만듦.
        /// </summary>
        protected virtual RenderTexture GetDestination(int width, int height)
        {
            if (targetTexture) return targetTexture;

            if (_ownedTexture && (_isFading || (_ownedTexture.width == width && _ownedTexture.height == height))) return _ownedTexture;

            ReleaseOwnedTexture();
            if (width <= 0 || height <= 0) return null;

            // 영상 복사만 하고 깊이 테스트가 없으므로 깊이 버퍼 없이 만듦.
            _ownedTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            _ownedTexture.name = "MediaPlaylist";
            _ownedTexture.Create();
            return _ownedTexture;
        }

        /// <summary>
        /// 직접 만든 RenderTexture가 있으면 해제·파괴함.
        /// </summary>
        protected virtual void ReleaseOwnedTexture()
        {
            if (!_ownedTexture) return;

            _ownedTexture.Release();
            Destroy(_ownedTexture);
            _ownedTexture = null;
        }

        /// <summary>
        /// 재생 목록이 쓰는 열기 옵션만 옮긴 새 옵션(반복·자동 재생·AudioSource 없음).
        /// </summary>
        private static MediaOpenOptions CopyOptions(MediaOpenOptions source)
        {
            if (source == null) return new MediaOpenOptions();

            return new MediaOpenOptions
            {
                OpenTimeoutSeconds = source.OpenTimeoutSeconds,
                Volume = source.Volume,
                Backend = source.Backend,
                Muted = source.Muted,
                HardwareDecoding = source.HardwareDecoding,
            };
        }
    }
}
