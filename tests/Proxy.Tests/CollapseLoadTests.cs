using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Proxy.Brokers;
using Proxy.Collapse;
using System.Diagnostics;
using System.Text;

namespace Proxy.Tests
{
    [TestFixture]
    [Category("Load")]
    public class CollapseLoadTests
    {
        private RequestCollapser _collapser = null!;
        private IBrokerClient _broker = null!;
        private ILogger<RequestCollapser> _logger = null!;
        private ICollapseKeyProvider _keyProvider = null!;

        [SetUp]
        public void SetUp()
        {
            _broker = Substitute.For<IBrokerClient>();
            _logger = Substitute.For<ILogger<RequestCollapser>>();
            _keyProvider = Substitute.For<ICollapseKeyProvider>();
            _keyProvider.GetCollapseKey(Arg.Any<HttpRequest>()).Returns("GET/key");
            _collapser = new RequestCollapser(_keyProvider, _logger);
        }

        private static HttpRequest FakeRequest(string key)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Method = "GET";
            ctx.Request.Path = key.StartsWith("/") ? key : "/" + key;
            return ctx.Request;
        }

        [Test]
        public async Task Collapse_ShouldHandleHighConcurrency_AndMeasurePerformance()
        {
            const int totalRequests = 10000;
            const int batchCount = 3;
            var fileKey = "GET/key";
            var payload = Encoding.UTF8.GetBytes("payload");
            var resp = Encoding.UTF8.GetBytes("response");
            var timeout = TimeSpan.FromSeconds(5);

            var stopwatch = new Stopwatch();
            stopwatch.Start();

            for (int batch = 1; batch <= batchCount; batch++)
            {
                var sendTcs = new TaskCompletionSource<string>();
                _broker.ClearReceivedCalls();
                _broker.SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
                       .Returns(sendTcs.Task);
                _broker.WaitForResponseAsync(fileKey, Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
                       .Returns(Task.FromResult((200, resp)));

                var tasks = Enumerable.Range(0, totalRequests)
                                      .Select(_ => _collapser.HandleRequestAsync(
                                          FakeRequest("key"), fileKey, payload, _broker, timeout, CancellationToken.None))
                                      .ToArray();

                _ = Task.Run(async () =>
                {
                    await Task.Delay(50);
                    sendTcs.SetResult(fileKey);
                });

                var results = await Task.WhenAll(tasks);

                foreach (var r in results)
                {
                    Assert.That(r.Body.SequenceEqual(resp), $"Некорректный ответ в батче {batch}");
                }

                await _broker.Received(1).SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            }

            stopwatch.Stop();

            TestContext.WriteLine(
                $"Выполнено {batchCount} батчей по {totalRequests} запросов за {stopwatch.ElapsedMilliseconds} мс " +
                $"({(double)(batchCount * totalRequests) / stopwatch.Elapsed.TotalSeconds:F2} req/sec).");

            Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(5000),
                "Нагрузочный тест занял слишком много времени — возможно, деградация производительности.");
        }
    }
}
