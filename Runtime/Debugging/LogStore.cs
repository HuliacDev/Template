using System;
using System.Collections.Generic;
using UnityEngine;

namespace HuliacDev.Debugging
{
    /// <summary>로그 뷰어가 거르는 로그 종류. Unity의 Error·Assert·Exception은 모두 Error로 묶음.</summary>
    public enum LogKind
    {
        Log = 0,
        Warning = 1,
        Error = 2
    }

    /// <summary>
    /// 로그가 들어온 순간의 상태(시각, 장면, 메모리, FPS). 화면에 그릴 글자를 만들 때 한 번만 만들어 두어
    /// 로그 뷰어를 열어 둔 동안 매 프레임 문자열을 새로 만들지 않게 함.
    /// </summary>
    public sealed class LogSample
    {
        /// <summary>앱을 켠 직후 FPS를 처음 재기 전(약 0.25초)이라 FPS가 없다는 값. 그래프의 최소·최대에서 빠짐.</summary>
        public const float NoFps = -1f;

        public readonly string SceneName;
        public readonly string TimeText;
        public readonly string MemoryText;
        public readonly string FpsText;
        public readonly float Time;
        public readonly float MemoryMb;
        public readonly float Fps;

        public LogSample(float time, string sceneName, float memoryMb, float fps)
        {
            SceneName = sceneName ?? string.Empty;
            TimeText = time.ToString("0.000");
            MemoryText = memoryMb.ToString("0.000");
            FpsText = fps >= 0f ? fps.ToString("0.000") : "-";
            Time = time;
            MemoryMb = memoryMb;
            Fps = fps;
        }

        /// <summary>FPS를 잰 뒤에 들어온 로그인지.</summary>
        public bool HasFps => Fps >= 0f;

        /// <summary>샘플 하나가 차지하는 대략의 메모리(바이트). 로그 용량 상한 계산에 씀.</summary>
        internal int EstimatedBytes =>
            IntPtr.Size * 5 + sizeof(float) * 3 +
            (TimeText.Length + MemoryText.Length + FpsText.Length) * sizeof(char);
    }

    /// <summary>로그 한 줄. 같은 문장·스택의 로그를 묶어 보기(collapse)에서는 Count가 늘어남.</summary>
    public sealed class LogEntry
    {
        public readonly string Condition;
        public readonly string StackTrace;
        public readonly LogSample Sample;
        public readonly int SampleIndex;
        public readonly LogType UnityType;
        public readonly LogKind Kind;

        /// <summary>묶어 보기에서 같은 로그가 들어온 횟수. 묶음의 대표 항목에서만 늘어남.</summary>
        public int Count { get; internal set; }

        internal LogEntry(string condition, string stackTrace, LogType unityType, LogSample sample, int sampleIndex)
        {
            Condition = condition ?? string.Empty;
            StackTrace = stackTrace ?? string.Empty;
            Sample = sample;
            SampleIndex = sampleIndex;
            UnityType = unityType;
            Kind = ToKind(unityType);
            Count = 1;
        }

        /// <summary>Unity 로그 종류를 거르기 단위로 바꿈.</summary>
        public static LogKind ToKind(LogType type)
        {
            switch (type)
            {
                case LogType.Log: return LogKind.Log;
                case LogType.Warning: return LogKind.Warning;
                default: return LogKind.Error;
            }
        }
    }

    /// <summary>
    /// 로그 뷰어의 로그 보관소. 로그를 받고, 같은 로그를 묶고, 종류·검색어로 걸러 화면에 보일 목록을 만듦.
    /// Unity 오브젝트를 쓰지 않는 순수 클래스라 테스트에서 시각·샘플을 직접 넣어 검증함.
    /// 다른 스레드의 로그는 <see cref="Enqueue"/> 로 받아 두었다가 메인 스레드에서 <see cref="DrainPending"/> 로 넣음.
    /// </summary>
    public sealed class LogStore
    {
        private const float BytesPerMb = 1024f * 1024f;

        // 다른 스레드에서 들어온 로그. 메인 스레드가 비울 때까지 잠금으로 보호함.
        private readonly List<PendingLog> _pending = new List<PendingLog>();
        // 비우는 동안 잠금을 오래 쥐지 않으려고 바꿔 쓰는 두 번째 목록.
        private readonly List<PendingLog> _draining = new List<PendingLog>();
        private readonly List<LogEntry> _all = new List<LogEntry>();
        private readonly List<LogEntry> _collapsed = new List<LogEntry>();
        private readonly List<LogEntry> _visible = new List<LogEntry>();
        private readonly List<LogSample> _samples = new List<LogSample>();
        // 같은 로그를 찾는 사전. 키는 (문장, 스택, 종류).
        private readonly Dictionary<LogKey, LogEntry> _collapsedByKey = new Dictionary<LogKey, LogEntry>();
        // 같은 문장·스택 문자열을 한 개만 두어 메모리를 아낌. 용량을 0으로 되돌릴 때 함께 비움.
        private readonly Dictionary<string, string> _internedStrings = new Dictionary<string, string>();
        private readonly int[] _counts = new int[3];
        private readonly int[] _collapsedCounts = new int[3];
        private readonly bool[] _kindVisible = { true, true, true };

        private string _filter = string.Empty;
        private double _usedBytes;
        private double _fpsSum;
        private double _memorySum;
        private float _minFps;
        private float _maxFps;
        private float _minMemoryMb;
        private float _maxMemoryMb;
        private int _version;
        private int _fpsCount;
        private bool _collapse;
        private bool _hasFps;

        /// <summary>로그와 샘플이 쓰는 메모리 상한(MB). 넘으면 모두 지움.</summary>
        public float MaxSizeMb { get; set; } = 20f;

        /// <summary>화면에 보일 로그(묶기·거르기·검색 반영).</summary>
        public IReadOnlyList<LogEntry> Visible => _visible;

        /// <summary>받은 모든 로그(묶기·거르기 없이 받은 순서).</summary>
        public IReadOnlyList<LogEntry> All => _all;

        /// <summary>로그마다 남긴 샘플(그래프에 씀).</summary>
        public IReadOnlyList<LogSample> Samples => _samples;

        /// <summary>로그와 샘플이 쓰는 대략의 메모리(MB).</summary>
        public float UsedMb => (float)(_usedBytes / BytesPerMb);

        /// <summary>로그를 넣거나 지울 때마다 바뀌는 값. 그래프가 다시 그릴지 정하는 데 씀.</summary>
        internal int Version => _version;

        /// <summary>FPS가 있는 샘플이 하나라도 있는지. 없으면 MinFps·MaxFps는 의미 없음.</summary>
        internal bool HasFps => _hasFps;

        // 보관 중인 모든 샘플의 최솟값·최댓값. 그래프 높이를 이것에 맞춰 가로로 넘겨도 위아래 범위가 바뀌지 않게 함.
        internal float MinFps => _minFps;
        internal float MaxFps => _maxFps;
        internal float MinMemoryMb => _minMemoryMb;
        internal float MaxMemoryMb => _maxMemoryMb;

        // 보관 중인 모든 샘플의 평균. FPS는 FPS가 있는 샘플만 셈.
        internal float AvgFps => _fpsCount > 0 ? (float)(_fpsSum / _fpsCount) : 0f;
        internal float AvgMemoryMb => _all.Count > 0 ? (float)(_memorySum / _all.Count) : 0f;

        /// <summary>같은 로그를 한 줄로 묶어 볼지.</summary>
        public bool Collapse
        {
            get => _collapse;
            set
            {
                if (_collapse == value) return;
                _collapse = value;
                RebuildVisible();
            }
        }

        /// <summary>검색어. 비우면 모두 보임. 대소문자를 가리지 않음.</summary>
        public string Filter
        {
            get => _filter;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(_filter, next, StringComparison.Ordinal)) return;
                _filter = next;
                RebuildVisible();
            }
        }

        /// <summary>
        /// 로그를 지워 메모리 상한을 넘겼을 때 알림. 넘긴 상한(MB)을 넘겨 줌.
        /// 로그 보관소가 직접 Unity 로그를 남기면 다시 이 보관소로 들어오므로, 알림만 하고 로그는 받는 쪽이 정함.
        /// </summary>
        public event Action<float> Cleared;

        /// <summary>종류별 로그 개수. 묶어 보기면 묶은 줄 수, 아니면 받은 로그 수.</summary>
        public int GetCount(LogKind kind) => _collapse ? _collapsedCounts[(int)kind] : _counts[(int)kind];

        /// <summary>종류가 보이게 걸러져 있는지.</summary>
        public bool IsKindVisible(LogKind kind) => _kindVisible[(int)kind];

        /// <summary>종류를 보이거나 숨김.</summary>
        public void SetKindVisible(LogKind kind, bool visible)
        {
            if (_kindVisible[(int)kind] == visible) return;
            _kindVisible[(int)kind] = visible;
            RebuildVisible();
        }

        /// <summary>다른 스레드에서 받은 로그를 보관함. 메인 스레드에서 <see cref="DrainPending"/> 로 넣음.</summary>
        public void Enqueue(string condition, string stackTrace, LogType type)
        {
            lock (_pending)
            {
                _pending.Add(new PendingLog(condition, stackTrace, type));
            }
        }

        /// <summary>
        /// 보관한 로그를 모두 넣음. 로그마다 sampleFactory로 그 순간의 샘플을 만듦. 새로 보이게 된 로그가 있으면 true.
        /// </summary>
        public bool DrainPending(Func<LogSample> sampleFactory)
        {
            lock (_pending)
            {
                if (_pending.Count == 0) return false;
                _draining.AddRange(_pending);
                _pending.Clear();
            }

            bool anyVisible = false;
            try
            {
                for (int i = 0; i < _draining.Count; i++)
                {
                    PendingLog log = _draining[i];
                    anyVisible |= Add(log.Condition, log.StackTrace, log.Type, sampleFactory());
                }
            }
            finally
            {
                // 중간에 예외가 나도 이미 넣은 로그를 다음에 다시 넣지 않게 비움.
                _draining.Clear();
            }

            return anyVisible;
        }

        /// <summary>
        /// 로그 하나를 넣음. 메모리 상한을 넘으면 모두 지우고 false. 화면에 보일 목록에 새 줄이 생기면 true.
        /// </summary>
        public bool Add(string condition, string stackTrace, LogType type, LogSample sample)
        {
            _version++;
            double addedBytes = 0d;
            condition = Intern(condition ?? string.Empty, ref addedBytes);
            stackTrace = Intern(stackTrace ?? string.Empty, ref addedBytes);

            _samples.Add(sample);
            addedBytes += sample.EstimatedBytes;

            LogEntry entry = new LogEntry(condition, stackTrace, type, sample, _samples.Count - 1);
            addedBytes += IntPtr.Size * 4 + sizeof(int) * 3;
            _usedBytes += addedBytes;

            if (_usedBytes / BytesPerMb > MaxSizeMb)
            {
                float limit = MaxSizeMb;
                Clear(false);
                Cleared?.Invoke(limit);
                return false;
            }

            int kind = (int)entry.Kind;
            _all.Add(entry);
            _counts[kind]++;
            AddToRange(sample);

            LogKey key = new LogKey(condition, stackTrace, entry.Kind);
            bool isNewGroup = !_collapsedByKey.TryGetValue(key, out LogEntry group);
            if (isNewGroup)
            {
                _collapsedByKey.Add(key, entry);
                _collapsed.Add(entry);
                _collapsedCounts[kind]++;
            }
            else
            {
                group.Count++;
            }

            if (_collapse && !isNewGroup) return false;
            if (!Passes(entry)) return false;

            _visible.Add(entry);
            return true;
        }

        /// <summary>
        /// 모든 로그·샘플·문자열 캐시를 지우고 쓰는 메모리를 0으로 되돌림. discardPending이면 아직 넣지 않은 다른 스레드의 로그도 버림
        /// (사용자가 누른 Clear). 장면을 불러올 때는 false로 불러, 새 장면의 Awake·OnEnable 로그(sceneLoaded보다 먼저 옴)를 남김.
        /// </summary>
        public void Clear(bool discardPending = true)
        {
            if (discardPending)
            {
                lock (_pending)
                {
                    _pending.Clear();
                }
            }


            _all.Clear();
            _collapsed.Clear();
            _visible.Clear();
            _samples.Clear();
            _collapsedByKey.Clear();
            _internedStrings.Clear();
            Array.Clear(_counts, 0, _counts.Length);
            Array.Clear(_collapsedCounts, 0, _collapsedCounts.Length);
            _usedBytes = 0d;
            _hasFps = false;
            _fpsSum = 0d;
            _memorySum = 0d;
            _fpsCount = 0;
            _version++;
        }

        private void AddToRange(LogSample sample)
        {
            _memorySum += sample.MemoryMb;
            if (_all.Count == 1)
            {
                _minMemoryMb = sample.MemoryMb;
                _maxMemoryMb = sample.MemoryMb;
            }
            else
            {
                _minMemoryMb = Math.Min(_minMemoryMb, sample.MemoryMb);
                _maxMemoryMb = Math.Max(_maxMemoryMb, sample.MemoryMb);
            }

            if (!sample.HasFps) return;

            _fpsSum += sample.Fps;
            _fpsCount++;

            _minFps = _hasFps ? Math.Min(_minFps, sample.Fps) : sample.Fps;
            _maxFps = _hasFps ? Math.Max(_maxFps, sample.Fps) : sample.Fps;
            _hasFps = true;
        }

        /// <summary>묶어 보기의 대표 항목을 찾음. 묶어 보기를 켰을 때 고른 로그를 계속 고르게 하는 데 씀.</summary>
        public LogEntry FindGroup(LogEntry entry)
        {
            if (entry == null) return null;
            return _collapsedByKey.TryGetValue(new LogKey(entry.Condition, entry.StackTrace, entry.Kind), out LogEntry group) ? group : null;
        }

        /// <summary>묶기·종류·검색어를 바꾼 뒤 화면에 보일 목록을 다시 만듦.</summary>
        private void RebuildVisible()
        {
            _visible.Clear();
            List<LogEntry> source = _collapse ? _collapsed : _all;
            for (int i = 0; i < source.Count; i++)
            {
                LogEntry entry = source[i];
                if (Passes(entry)) _visible.Add(entry);
            }
        }

        /// <summary>종류와 검색어를 통과하는지.</summary>
        private bool Passes(LogEntry entry)
        {
            if (!_kindVisible[(int)entry.Kind]) return false;
            return _filter.Length == 0 || entry.Condition.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>같은 문자열이 이미 있으면 그것을 쓰고, 없으면 넣고 그 크기를 더함.</summary>
        private string Intern(string text, ref double addedBytes)
        {
            if (_internedStrings.TryGetValue(text, out string cached)) return cached;

            _internedStrings.Add(text, text);
            addedBytes += text.Length * sizeof(char) + IntPtr.Size;
            return text;
        }

        private readonly struct PendingLog
        {
            public readonly string Condition;
            public readonly string StackTrace;
            public readonly LogType Type;

            public PendingLog(string condition, string stackTrace, LogType type)
            {
                Condition = condition;
                StackTrace = stackTrace;
                Type = type;
            }
        }

        private readonly struct LogKey : IEquatable<LogKey>
        {
            private readonly string _condition;
            private readonly string _stackTrace;
            private readonly LogKind _kind;

            // 같은 문장·스택이라도 종류가 다르면 따로 묶음(스택 추적을 끈 빌드에서 Log와 Error가 섞이지 않게).
            public LogKey(string condition, string stackTrace, LogKind kind)
            {
                _condition = condition;
                _stackTrace = stackTrace;
                _kind = kind;
            }

            public bool Equals(LogKey other) =>
                _kind == other._kind &&
                string.Equals(_condition, other._condition, StringComparison.Ordinal) &&
                string.Equals(_stackTrace, other._stackTrace, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is LogKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (((_condition.GetHashCode() * 397) ^ _stackTrace.GetHashCode()) * 397) ^ (int)_kind;
                }
            }
        }
    }
}
