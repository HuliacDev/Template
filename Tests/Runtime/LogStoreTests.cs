using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using HuliacDev.Debugging;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 로그 뷰어의 로그 보관소(LogStore) 검증. Unity 오브젝트를 쓰지 않는 순수 클래스라 샘플을 직접 넣어 [Test]로 확인함.
    /// </summary>
    public class LogStoreTests
    {
        private static LogSample Sample() => new LogSample(1f, "Scene", 10f, 60f);

        /// <summary>종류별 개수를 세고, Error·Assert·Exception은 Error로 묶어야 함.</summary>
        [Test]
        public void 종류별로_세고_오류_계열은_Error로_묶는다()
        {
            LogStore store = new LogStore();
            store.Add("a", "s", LogType.Log, Sample());
            store.Add("b", "s", LogType.Warning, Sample());
            store.Add("c", "s", LogType.Error, Sample());
            store.Add("d", "s", LogType.Exception, Sample());
            store.Add("e", "s", LogType.Assert, Sample());

            Assert.AreEqual(1, store.GetCount(LogKind.Log));
            Assert.AreEqual(1, store.GetCount(LogKind.Warning));
            Assert.AreEqual(3, store.GetCount(LogKind.Error));
            Assert.AreEqual(5, store.Visible.Count);
        }

        /// <summary>묶어 보기에서는 같은 문장·스택의 로그가 한 줄이 되고 그 줄의 Count가 늘어야 함.</summary>
        [Test]
        public void 묶어_보기는_같은_로그를_한_줄로_세고_Count를_늘린다()
        {
            LogStore store = new LogStore();
            store.Add("same", "stack", LogType.Log, Sample());
            store.Add("same", "stack", LogType.Log, Sample());
            store.Add("same", "other stack", LogType.Log, Sample());

            store.Collapse = true;

            Assert.AreEqual(2, store.Visible.Count, "스택이 다른 로그는 다른 줄이어야 함");
            Assert.AreEqual(2, store.Visible[0].Count);
            Assert.AreEqual(2, store.GetCount(LogKind.Log), "묶어 보기 개수는 줄 수");

            store.Add("same", "stack", LogType.Log, Sample());
            Assert.AreEqual(2, store.Visible.Count, "이미 있는 묶음에 들어온 로그는 줄을 더하지 않아야 함");
            Assert.AreEqual(3, store.Visible[0].Count);

            store.Collapse = false;
            Assert.AreEqual(4, store.Visible.Count);
            Assert.AreEqual(4, store.GetCount(LogKind.Log));
        }

        /// <summary>스택 추적을 끈 빌드처럼 문장·스택이 같아도 종류가 다르면 따로 묶어야 함.</summary>
        [Test]
        public void 묶어_보기는_종류가_다르면_따로_묶는다()
        {
            LogStore store = new LogStore { Collapse = true };
            store.Add("same", string.Empty, LogType.Log, Sample());
            store.Add("same", string.Empty, LogType.Error, Sample());

            Assert.AreEqual(2, store.Visible.Count);
            Assert.AreEqual(1, store.GetCount(LogKind.Error));

            store.SetKindVisible(LogKind.Log, false);
            Assert.AreEqual(1, store.Visible.Count, "Log를 숨겨도 Error 줄은 보여야 함");
            Assert.AreEqual(LogKind.Error, store.Visible[0].Kind);
        }

        /// <summary>Clear는 아직 넣지 않은 다른 스레드의 로그도 버려야 함.</summary>
        [Test]
        public void Clear는_넣기_전의_로그도_버린다()
        {
            LogStore store = new LogStore();
            store.Enqueue("old", "s", LogType.Log);
            store.Clear();

            Assert.IsFalse(store.DrainPending(Sample));
            Assert.AreEqual(0, store.All.Count);
        }

        /// <summary>종류 거르기와 검색어(대소문자 무시)를 함께 적용해야 함.</summary>
        [Test]
        public void 종류와_검색어로_거른다()
        {
            LogStore store = new LogStore();
            store.Add("Player Joined", "s", LogType.Log, Sample());
            store.Add("player left", "s", LogType.Warning, Sample());
            store.Add("Network error", "s", LogType.Error, Sample());

            store.Filter = "PLAYER";
            Assert.AreEqual(2, store.Visible.Count);

            store.SetKindVisible(LogKind.Warning, false);
            Assert.AreEqual(1, store.Visible.Count);
            Assert.AreEqual("Player Joined", store.Visible[0].Condition);

            store.Add("player again", "s", LogType.Warning, Sample());
            store.Add("player back", "s", LogType.Log, Sample());
            Assert.AreEqual(2, store.Visible.Count, "새 로그에도 거르기가 적용되어야 함");
        }

        /// <summary>메모리 상한을 넘으면 모두 지우고 Cleared로 알려야 함.</summary>
        [Test]
        public void 메모리_상한을_넘으면_모두_지우고_알린다()
        {
            LogStore store = new LogStore { MaxSizeMb = 0.001f };
            float notified = -1f;
            store.Cleared += limit => notified = limit;

            for (int i = 0; i < 100 && notified < 0f; i++)
            {
                store.Add(new string('x', 100) + i, "stack" + i, LogType.Log, Sample());
            }

            Assert.AreEqual(0.001f, notified, 0.0000001f, "상한을 넘었는데 알림이 없음");
            Assert.AreEqual(0, store.All.Count);
            Assert.AreEqual(0, store.Samples.Count);
            Assert.AreEqual(0f, store.UsedMb, 0.0001f);
        }

        /// <summary>다른 스레드에서 받은 로그는 DrainPending에서 들어온 순서대로 넣어야 함.</summary>
        [Test]
        public void 다른_스레드의_로그를_DrainPending에서_넣는다()
        {
            LogStore store = new LogStore();
            Task.Run(() =>
            {
                store.Enqueue("first", "s", LogType.Log);
                store.Enqueue("second", "s", LogType.Warning);
            }).Wait();

            Assert.AreEqual(0, store.All.Count, "DrainPending 전에는 넣지 않아야 함");
            Assert.IsTrue(store.DrainPending(Sample));
            Assert.AreEqual(2, store.All.Count);
            Assert.AreEqual("first", store.All[0].Condition);
            Assert.AreEqual(LogKind.Warning, store.All[1].Kind);
            Assert.IsFalse(store.DrainPending(Sample), "비운 뒤에는 넣을 것이 없어야 함");
        }

        /// <summary>Clear는 로그·샘플·개수·사용량을 모두 0으로 되돌려야 함.</summary>
        [Test]
        public void Clear는_모두_비운다()
        {
            LogStore store = new LogStore();
            store.Add("a", "s", LogType.Error, Sample());
            store.Clear();

            Assert.AreEqual(0, store.All.Count);
            Assert.AreEqual(0, store.Visible.Count);
            Assert.AreEqual(0, store.GetCount(LogKind.Error));
            Assert.AreEqual(0f, store.UsedMb, 0.0001f);
        }

        /// <summary>FPS를 처음 재기 전의 샘플은 FPS 없음으로 표시돼야 함(그래프 Min FPS가 0으로 잡히지 않게).</summary>
        [Test]
        public void FPS를_재기_전_샘플은_FPS_없음으로_표시한다()
        {
            LogSample before = new LogSample(0.1f, "Scene", 10f, LogSample.NoFps);
            LogSample after = new LogSample(1f, "Scene", 10f, 59.5f);

            Assert.IsFalse(before.HasFps, "재기 전 샘플에 FPS가 있다고 봄");
            Assert.AreEqual("-", before.FpsText);
            Assert.IsTrue(after.HasFps, "잰 뒤 샘플에 FPS가 없다고 봄");
            Assert.AreEqual(59.5f.ToString("0.000"), after.FpsText);
        }

        /// <summary>그래프 높이와 평균은 보관 중인 전체 로그의 값을 써야 함(가로로 넘겨도 위아래가 바뀌지 않게). 지우면 처음부터 다시 셈.</summary>
        [Test]
        public void 전체_샘플의_FPS_메모리_범위와_평균을_기억하고_지우면_다시_센다()
        {
            LogStore store = new LogStore();
            store.Add("a", string.Empty, LogType.Log, new LogSample(0f, "S", 50f, LogSample.NoFps));
            store.Add("b", string.Empty, LogType.Log, new LogSample(1f, "S", 40f, 120f));
            store.Add("c", string.Empty, LogType.Log, new LogSample(2f, "S", 70f, 60f));

            Assert.IsTrue(store.HasFps);
            Assert.AreEqual(60f, store.MinFps, "FPS 없는 샘플이 최솟값에 들어감");
            Assert.AreEqual(120f, store.MaxFps);
            Assert.AreEqual(40f, store.MinMemoryMb);
            Assert.AreEqual(70f, store.MaxMemoryMb);
            Assert.AreEqual(90f, store.AvgFps, 0.001f, "FPS 없는 샘플이 평균에 들어감");
            Assert.AreEqual(160f / 3f, store.AvgMemoryMb, 0.001f);

            int version = store.Version;
            store.Clear();
            Assert.AreNotEqual(version, store.Version, "지워도 그래프가 다시 그려지지 않음");
            Assert.IsFalse(store.HasFps, "지운 뒤에도 FPS 범위가 남음");

            store.Add("d", string.Empty, LogType.Log, new LogSample(3f, "S", 30f, 100f));
            Assert.AreEqual(100f, store.MinFps);
            Assert.AreEqual(100f, store.MaxFps);
            Assert.AreEqual(30f, store.MinMemoryMb);
            Assert.AreEqual(30f, store.MaxMemoryMb);
            Assert.AreEqual(100f, store.AvgFps, 0.001f, "지운 뒤에도 예전 FPS가 평균에 남음");
            Assert.AreEqual(30f, store.AvgMemoryMb, 0.001f);
        }
    }
}
