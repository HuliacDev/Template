using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using HuliacDev.Network;

namespace HuliacDev.Tests
{
    /// <summary>
    /// ApiManagerBase 단발성 로그 대기열 검증. 사내 로그 서버가 503을 돌려주거나 응답하지 않으면 공개 로그 메서드를 await 한 코드가
    /// 재시도 동안 멈췄음. 이제 메서드는 대기열에 넣고 바로 돌아오고, 대기열은 호출 순서대로 하나씩 보내며 파괴되면 멈춰야 함.
    /// 에디터에서는 ApiRetryUtil이 실제 전송을 생략하므로, 대기열이 로그 한 건을 보내는 처리를 바꿔 로컬 서버로 직접 보냄.
    /// 루프백 서버라 인터넷이 필요 없어 requireInternetAccess: false로 보내고, 네트워크 어댑터가 끊긴 환경에서는 판정 불가로 둠.
    /// </summary>
    public class ApiManagerBaseLogQueueTests
    {
        private const string ApiUrl = "https://api.example.com/v1/run?key=secret";
        private const string CallMessage = "Call API " + ApiUrl;

        /// <summary>
        /// 시험용 ApiManagerBase. 기다리는 로그 상한을 바꿀 수 있게 함.
        /// </summary>
        private class TestApiManager : ApiManagerBase
        {
            public int PendingLogLimit = 100;

            protected override int MaxPendingLogCount => PendingLogLimit;

            /// <summary>
            /// 싱글톤 검사를 건너뜀. 소비 프로젝트가 테스트 씬에 ApiManagerBase를 먼저 띄우면 이 매니저가 중복으로 판정되어 파괴되기 때문임.
            /// 원본으로 표시되지 않으므로 종료 요청·이벤트를 구독하지 않고 시작 로그도 보내지 않음.
            /// </summary>
            protected override void Awake()
            {
            }
        }

        private readonly List<string> _sentMessages = new List<string>();
        private List<string> _canceledMessages = new List<string>();
        private GameObject _go;
        private TestApiManager _manager;
        private CancellationTokenSource _testCts;
        private UniTaskCompletionSource _gate;
        private TcpListener _silentServer;
        private ServiceUnavailableServer _unavailableServer;
        private string _silentServerUrl;

        /// <summary>
        /// 매니저를 만듦. 파괴할 때 OnDestroy가 불리도록 켜진 오브젝트에 붙임.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _sentMessages.Clear();
            // 앞 테스트에서 취소된 요청이 다음 프레임에 기록해도 이 테스트의 목록에 섞이지 않도록 새로 만듦.
            _canceledMessages = new List<string>();
            _testCts = new CancellationTokenSource();

            _go = new GameObject("ApiManagerBaseLogQueueTests");
            _manager = _go.AddComponent<TestApiManager>();
        }

        /// <summary>
        /// 매니저를 먼저 파괴해 전송 루프와 보내는 중인 요청을 멈춘 뒤 로컬 서버를 닫음.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_go) UnityEngine.Object.DestroyImmediate(_go);

            _testCts.Cancel();
            _testCts.Dispose();
            _gate = null;

            if (_silentServer != null)
            {
                _silentServer.Stop();
                _silentServer = null;
            }

            if (_unavailableServer != null)
            {
                _unavailableServer.Dispose();
                _unavailableServer = null;
            }
        }

        /// <summary>
        /// 앞 로그가 응답하지 않는 서버에 묶여 있어도 공개 로그 메서드는 모두 그 자리에서 끝나야 함.
        /// 전에는 재시도가 끝날 때까지 끝나지 않아, 외부 API 호출 직전에 Call 로그를 await 하면 관람객 흐름이 그만큼 멈췄음.
        /// 대기열은 하나씩 보내므로 앞 로그가 끝나기 전에는 뒤 로그를 보내지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 응답하지_않는_서버로_보내는_중에도_공개_로그_메서드는_바로_끝난다()
        {
            AssumeNetworkReachable();
            StartSilentServer();
            _manager.SetPendingLogSenderForTesting(SendToSilentServerAsync);

            return UniTask.ToCoroutine(async () =>
            {
                await _manager.SendExternalApiCallLogAsync(ApiUrl).AwaitWithRealtimeTimeout(1f, "대기열에 넣기만 해야 하는데 전송을 기다림");
                await WaitUntilAsync(() => _sentMessages.Count == 1, 3f, "첫 로그를 보내기 시작하지 않음");

                UniTask[] calls =
                {
                    _manager.SendMoveIdleLogAsync(),
                    _manager.SendMoveIdleTimeoutLogAsync(),
                    _manager.SendExternalApiCallLogAsync(ApiUrl),
                    _manager.SendExternalApiReturnLogAsync(false, "HTTP 503"),
                    _manager.SendExternalApiReturnSuccessLogAsync(),
                    _manager.SendExternalApiReturnFailLogAsync("HTTP 503"),
                };

                for (int i = 0; i < calls.Length; i++)
                {
                    Assert.AreEqual(UniTaskStatus.Succeeded, calls[i].Status, $"{i}번째 공개 로그 메서드가 전송을 기다림");
                }

                int result = await _manager.ExecuteWithExternalApiLoggingAsync(ApiUrl, () => UniTask.FromResult(42))
                    .AwaitWithRealtimeTimeout(1f);
                Assert.AreEqual(42, result, "외부 API 결과가 그대로 돌아오지 않음");

                await UniTask.Delay(TimeSpan.FromSeconds(0.3), DelayType.UnscaledDeltaTime);
                CollectionAssert.AreEqual(new[] { CallMessage }, _sentMessages, "앞 로그가 끝나기 전에 뒤 로그를 보냄");
            });
        }

        /// <summary>
        /// 503을 돌려주는 서버에도 로그는 호출 순서대로 도착해야 하고, 한 로그의 재시도가 끝난 뒤에 다음 로그를 보내야 함.
        /// 전에는 로그마다 따로 재시도해, 서로 다른 로그의 요청이 섞여 도착했음(Call → Return 순서만 따로 지켰음).
        /// </summary>
        [UnityTest]
        public IEnumerator 서버가_503을_돌려주면_재시도를_마친_뒤_다음_로그를_호출_순서대로_보낸다()
        {
            AssumeNetworkReachable();
            _unavailableServer = new ServiceUnavailableServer();
            _manager.SetPendingLogSenderForTesting(SendToUnavailableServerAsync);

            return UniTask.ToCoroutine(async () =>
            {
                await _manager.SendExternalApiCallLogAsync(ApiUrl);
                await _manager.SendExternalApiReturnFailLogAsync("HTTP 500");
                await _manager.SendMoveIdleLogAsync();
                await _manager.SendMoveIdleTimeoutLogAsync();
                await _manager.SendExternalApiReturnSuccessLogAsync();

                await WaitUntilAsync(() => _unavailableServer.GetPaths().Length >= 10, 10f, "로그 5개를 두 번씩 보낸 요청 10건이 서버에 닿지 않음");

                CollectionAssert.AreEqual(
                    new[] { CallMessage, "Return fail: HTTP 500", "move_idle", "move_idle_timeout", "Return OK" },
                    _sentMessages,
                    "보낸 로그의 순서가 호출 순서와 다름");
                CollectionAssert.AreEqual(
                    new[] { "/log?i=0", "/log?i=0", "/log?i=1", "/log?i=1", "/log?i=2", "/log?i=2", "/log?i=3", "/log?i=3", "/log?i=4", "/log?i=4" },
                    _unavailableServer.GetPaths(),
                    "앞 로그의 재시도가 끝나기 전에 다음 로그의 요청이 서버에 닿음");
            });
        }

        /// <summary>
        /// 파괴되면 보내는 중인 로그를 취소하고, 기다리던 로그와 파괴 뒤에 들어온 로그는 보내지 않아야 함.
        /// 남겨 두면 파괴된 매니저의 전송 루프가 서버가 살아날 때까지 재시도를 이어감.
        /// </summary>
        [UnityTest]
        public IEnumerator 파괴되면_보내는_중인_로그를_취소하고_남은_로그를_보내지_않는다()
        {
            AssumeNetworkReachable();
            StartSilentServer();
            _manager.SetPendingLogSenderForTesting(SendToSilentServerAsync);

            return UniTask.ToCoroutine(async () =>
            {
                await _manager.SendMoveIdleLogAsync();
                await _manager.SendMoveIdleTimeoutLogAsync();
                await _manager.SendExternalApiCallLogAsync(ApiUrl);
                await WaitUntilAsync(() => _sentMessages.Count == 1, 3f, "첫 로그를 보내기 시작하지 않음");

                UnityEngine.Object.Destroy(_go);
                await WaitUntilAsync(() => _canceledMessages.Contains("move_idle"), 3f, "파괴됐는데 보내는 중인 로그가 취소되지 않음");

                await UniTask.Delay(TimeSpan.FromSeconds(0.3), DelayType.UnscaledDeltaTime);
                CollectionAssert.AreEqual(new[] { "move_idle" }, _sentMessages, "파괴된 뒤 기다리던 로그를 보냄");

                await _manager.SendMoveIdleLogAsync().AwaitWithRealtimeTimeout(1f);
                await UniTask.Delay(TimeSpan.FromSeconds(0.1), DelayType.UnscaledDeltaTime);
                CollectionAssert.AreEqual(new[] { "move_idle" }, _sentMessages, "파괴된 뒤 넣은 로그를 보냄");
            });
        }

        /// <summary>
        /// 기다리는 로그가 상한에 닿으면 가장 오래된 로그를 버리고 새 로그를 넣어야 함. 보내는 중인 로그는 상한에 세지 않음.
        /// 상한이 없으면 서버가 오래 죽어 있는 동안 대기열이 끝없이 쌓임.
        /// </summary>
        [UnityTest]
        public IEnumerator 기다리는_로그가_상한에_닿으면_가장_오래된_것부터_버린다() => UniTask.ToCoroutine(async () =>
        {
            _manager.PendingLogLimit = 2;
            _gate = new UniTaskCompletionSource();
            _manager.SetPendingLogSenderForTesting(SendThroughGateAsync);

            await _manager.SendExternalApiCallLogAsync(ApiUrl);
            await WaitUntilAsync(() => _sentMessages.Count == 1, 3f, "첫 로그를 보내기 시작하지 않음");
            await _manager.SendExternalApiReturnFailLogAsync("HTTP 503");
            await _manager.SendMoveIdleLogAsync();
            await _manager.SendMoveIdleTimeoutLogAsync();

            _gate.TrySetResult();
            await WaitUntilAsync(() => _sentMessages.Count >= 3, 3f, "남은 로그를 보내지 않음");
            await UniTask.Delay(TimeSpan.FromSeconds(0.1), DelayType.UnscaledDeltaTime);

            CollectionAssert.AreEqual(new[] { CallMessage, "move_idle", "move_idle_timeout" }, _sentMessages,
                "상한을 넘었을 때 가장 오래 기다린 로그(Return fail)가 아닌 로그를 버렸거나 하나도 버리지 않음");
        });

        /// <summary>
        /// 외부 API 호출 도중 호출자의 토큰이 취소되고 호출이 실패해도 Return fail은 Call 뒤에 빠지지 않고 가야 하며,
        /// 예외 메시지의 쿼리 스트링(API 키 등)은 지워져야 함. 이미 보내기 시작한 Call 로그도 그 취소로 멈추지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 외부_API_호출이_실패하면_토큰이_취소돼도_Return_fail을_Call_뒤에_보내고_쿼리_스트링을_지운다() => UniTask.ToCoroutine(async () =>
        {
            _gate = new UniTaskCompletionSource();
            _manager.SetPendingLogSenderForTesting(SendThroughGateAsync);
            using CancellationTokenSource callerCts = new CancellationTokenSource();

            try
            {
                await _manager.ExecuteWithExternalApiLoggingAsync<int>(ApiUrl, async () =>
                {
                    // Call 로그를 보내는 중에 호출자가 취소하고 호출이 실패한 경우.
                    await WaitUntilAsync(() => _sentMessages.Count == 1, 3f, "Call 로그를 보내기 시작하지 않음");
                    callerCts.Cancel();
                    throw new InvalidOperationException("Request failed: " + ApiUrl);
                }, callerCts.Token);

                Assert.Fail("외부 API 호출의 예외가 다시 던져지지 않음");
            }
            catch (InvalidOperationException)
            {
            }

            _gate.TrySetResult();
            await WaitUntilAsync(() => _sentMessages.Count >= 2, 3f, "Return fail 로그를 보내지 않음");

            CollectionAssert.AreEqual(
                new[] { CallMessage, "Return fail: Request failed: https://api.example.com/v1/run?[REDACTED]" },
                _sentMessages,
                "Return fail이 빠졌거나 순서가 바뀌었거나 쿼리 스트링이 남음");
            CollectionAssert.IsEmpty(_canceledMessages, "보내기 시작한 Call 로그가 호출자 토큰 취소로 멈춤");
        });

        /// <summary>
        /// 외부 API 호출이 성공해 돌아온 직후 호출자가 토큰을 취소해도 Return OK는 빠지지 않아야 하고,
        /// 그 토큰으로 넣은 Call 로그도 이미 보내기 시작했으면 끝까지 보내야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 외부_API_호출이_성공한_직후_토큰이_취소돼도_Call과_Return_OK를_보낸다() => UniTask.ToCoroutine(async () =>
        {
            _gate = new UniTaskCompletionSource();
            _manager.SetPendingLogSenderForTesting(SendThroughGateAsync);
            using CancellationTokenSource callerCts = new CancellationTokenSource();

            int result = await _manager.ExecuteWithExternalApiLoggingAsync<int>(ApiUrl, async () =>
            {
                // Call 로그를 보내기 시작한 뒤에 호출이 끝나게 함.
                await WaitUntilAsync(() => _sentMessages.Count == 1, 3f, "Call 로그를 보내기 시작하지 않음");
                return 42;
            }, callerCts.Token);
            callerCts.Cancel();

            _gate.TrySetResult();
            await WaitUntilAsync(() => _sentMessages.Count >= 2, 3f, "Return OK 로그를 보내지 않음");

            Assert.AreEqual(42, result, "외부 API 결과가 그대로 돌아오지 않음");
            CollectionAssert.AreEqual(new[] { CallMessage, "Return OK" }, _sentMessages, "Return OK가 빠졌거나 순서가 바뀜");
            CollectionAssert.IsEmpty(_canceledMessages, "보내기 시작한 Call 로그가 호출자 토큰 취소로 멈춤");
        });

        /// <summary>
        /// 기다리는 동안 넘긴 토큰이 취소된 로그는 건너뛰고 다음 로그를 보내야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 보내기_전에_토큰이_취소된_로그는_건너뛴다() => UniTask.ToCoroutine(async () =>
        {
            _gate = new UniTaskCompletionSource();
            _manager.SetPendingLogSenderForTesting(SendThroughGateAsync);
            using CancellationTokenSource callerCts = new CancellationTokenSource();

            await _manager.SendMoveIdleLogAsync();
            await _manager.SendExternalApiCallLogAsync(ApiUrl, callerCts.Token);
            await _manager.SendMoveIdleTimeoutLogAsync();
            callerCts.Cancel();

            _gate.TrySetResult();
            await WaitUntilAsync(() => _sentMessages.Count >= 2, 3f, "남은 로그를 보내지 않음");
            await UniTask.Delay(TimeSpan.FromSeconds(0.1), DelayType.UnscaledDeltaTime);

            CollectionAssert.AreEqual(new[] { "move_idle", "move_idle_timeout" }, _sentMessages, "취소된 로그를 보냈거나 다음 로그를 보내지 않음");
        });

        /// <summary>
        /// 로그를 기록하고 문이 열릴 때까지 기다리는 전송 처리. 서버 없이 대기열이 앞 로그를 보내는 중인 상태를 만듦. 취소되면 그 로그를 기록함.
        /// </summary>
        private async UniTask SendThroughGateAsync(string message, CancellationToken cancellationToken)
        {
            List<string> canceledMessages = _canceledMessages;
            _sentMessages.Add(message);

            try
            {
                await _gate.Task.AttachExternalCancellation(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                canceledMessages.Add(message);
                throw;
            }
        }

        /// <summary>
        /// 로그를 기록하고 응답하지 않는 로컬 서버로 한 번 보내는 전송 처리. 취소되면 그 로그를 기록함.
        /// 취소는 다음 프레임에 처리되므로, 테스트가 끝난 뒤의 취소가 다음 테스트에 섞이지 않게 시작할 때의 목록에 기록함.
        /// </summary>
        private async UniTask SendToSilentServerAsync(string message, CancellationToken cancellationToken)
        {
            List<string> canceledMessages = _canceledMessages;
            _sentMessages.Add(message);

            try
            {
                await ApiRetryUtil.GetTextWithRetryAsync(_silentServerUrl, "test", null, cancellationToken, 1, 0.1f,
                    attemptTimeoutSeconds: 30, requireInternetAccess: false);
            }
            catch (OperationCanceledException)
            {
                canceledMessages.Add(message);
                throw;
            }
        }

        /// <summary>
        /// 로그를 기록하고 503을 돌려주는 로컬 서버로 두 번(한 번 재시도) 보내는 전송 처리.
        /// 서버가 받은 순서대로 기록하도록 경로에 몇 번째 로그인지 넣음(로그 문구를 주소에 넣으면 주소 정규화로 비교가 흔들림).
        /// </summary>
        private async UniTask SendToUnavailableServerAsync(string message, CancellationToken cancellationToken)
        {
            int index = _sentMessages.Count;
            _sentMessages.Add(message);

            await ApiRetryUtil.GetTextWithRetryAsync($"http://127.0.0.1:{_unavailableServer.Port}/log?i={index}", "test", null, cancellationToken,
                2, 0.05f, attemptTimeoutSeconds: 5, requireInternetAccess: false);
        }

        /// <summary>
        /// 연결은 받지만 응답하지 않는 서버를 띄움. Accept를 부르지 않는 로컬 TcpListener로 흉내 냄(운영체제가 연결을 받아 두기만 함).
        /// </summary>
        private void StartSilentServer()
        {
            _silentServer = new TcpListener(IPAddress.Loopback, 0);
            _silentServer.Start();
            _silentServerUrl = $"http://127.0.0.1:{((IPEndPoint)_silentServer.LocalEndpoint).Port}/log?message=move_idle";
        }

        /// <summary>
        /// 조건이 참이 될 때까지 기다리되, 실시간 제한 시간을 넘기면 실패로 끝냄. 테스트가 끝나면 기다림을 취소함.
        /// </summary>
        private UniTask WaitUntilAsync(Func<bool> condition, float timeoutSeconds, string failureMessage)
        {
            return UniTask.WaitUntil(condition, cancellationToken: _testCts.Token).AwaitWithRealtimeTimeout(timeoutSeconds, failureMessage);
        }

        /// <summary>
        /// 네트워크 어댑터가 끊겨 있으면 ApiRetryUtil이 요청 전에 포기하므로, 이 경우 테스트를 판정 불가로 둠.
        /// </summary>
        private static void AssumeNetworkReachable()
        {
            Assume.That(InternetConnectivity.IsNetworkConnected, Is.True,
                "네트워크 미연결로 판정되어 요청 전에 포기하므로 검증할 수 없음");
        }

        /// <summary>
        /// 요청마다 503을 돌려주고, 받은 요청의 경로를 받은 순서대로 기록하는 로컬 HTTP 서버. 연결을 하나씩 처리함.
        /// </summary>
        private sealed class ServiceUnavailableServer : IDisposable
        {
            private static readonly byte[] Response = Encoding.ASCII.GetBytes(
                "HTTP/1.1 503 Service Unavailable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<string> _paths = new List<string>();

            public int Port { get; }

            /// <summary>
            /// 빈 포트에서 서버를 열고 스레드 풀에서 연결을 받기 시작함.
            /// </summary>
            public ServiceUnavailableServer()
            {
                _listener.Start();
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                Task.Run(AcceptLoopAsync);
            }

            /// <summary>
            /// 지금까지 받은 요청 경로를 받은 순서대로 돌려줌.
            /// </summary>
            public string[] GetPaths()
            {
                lock (_paths)
                {
                    return _paths.ToArray();
                }
            }

            /// <summary>
            /// 서버를 닫음. 기다리던 Accept가 예외로 끝나 연결 받기 루프도 끝남.
            /// </summary>
            public void Dispose()
            {
                _listener.Stop();
            }

            /// <summary>
            /// 연결을 하나씩 받아 요청 줄의 경로를 기록하고 503으로 답한 뒤 끊음.
            /// </summary>
            private async Task AcceptLoopAsync()
            {
                while (true)
                {
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync();
                    }
                    catch (Exception)
                    {
                        // 서버를 닫으면 Accept가 예외로 끝남.
                        return;
                    }

                    try
                    {
                        using (client)
                        using (NetworkStream stream = client.GetStream())
                        using (StreamReader reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true))
                        {
                            string requestLine = await reader.ReadLineAsync();
                            string header;
                            do
                            {
                                header = await reader.ReadLineAsync();
                            }
                            while (!string.IsNullOrEmpty(header));

                            string[] parts = requestLine == null ? Array.Empty<string>() : requestLine.Split(' ');
                            if (parts.Length > 1)
                            {
                                lock (_paths)
                                {
                                    _paths.Add(parts[1]);
                                }
                            }

                            await stream.WriteAsync(Response, 0, Response.Length);
                        }
                    }
                    catch (Exception)
                    {
                        // 클라이언트가 먼저 끊으면 읽기·쓰기가 실패함. 다음 연결을 계속 받음.
                    }
                }
            }
        }
    }
}
