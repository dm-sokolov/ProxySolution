using Microsoft.AspNetCore.Http;
using NSubstitute;
using NUnit.Framework;
using Proxy.Brokers;
using Proxy.Collapse;
using System.Text;

namespace Proxy.Tests
{
    [TestFixture]
    public class FileBrokerCollapserIntegrationTests
    {
        private IBrokerClient _broker;
        private RequestCollapser _collapser;

        [SetUp]
        public void Setup()
        {
            _broker = Substitute.For<IBrokerClient>();
            var keyProvider = new DefaultCollapseKeyProvider();
            var logger = Substitute.For<Microsoft.Extensions.Logging.ILogger<RequestCollapser>>();
            _collapser = new RequestCollapser(keyProvider, logger);
        }

        private static HttpRequest FakeRequest(string path)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = HttpMethods.Get;
            context.Request.Path = "/" + path;
            return context.Request;
        }

        [Test]
        public async Task Collapse_ShouldSendOnlyOneRequest_WhenMultipleIdentical()
        {
            var fileKey = "GET/key";
            var payload = Encoding.UTF8.GetBytes("payload");
            var responseBytes = Encoding.UTF8.GetBytes("resp");

            var sendTaskCompletion = new TaskCompletionSource<string>();
            _broker.SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
                   .Returns(sendTaskCompletion.Task);
            _broker.WaitForResponseAsync(fileKey, Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult((200, responseBytes)));

            var req = FakeRequest("key");
            var timeout = TimeSpan.FromSeconds(1);

            var t1 = _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None);
            var t2 = _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None);
            var t3 = _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None);

            sendTaskCompletion.SetResult(fileKey);

            var results = await Task.WhenAll(t1, t2, t3);

            Assert.That(results.All(r => r.Body.SequenceEqual(responseBytes)));
            await _broker.Received(1).SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Collapse_ShouldForwardDifferentKeysSeparately()
        {
            var payload1 = Encoding.UTF8.GetBytes("p1");
            var payload2 = Encoding.UTF8.GetBytes("p2");
            var resp1 = Encoding.UTF8.GetBytes("r1");
            var resp2 = Encoding.UTF8.GetBytes("r2");

            _broker.SendRequestAsync("GET/k1", Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult("GET/k1"));
            _broker.SendRequestAsync("GET/k2", Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult("GET/k2"));

            _broker.WaitForResponseAsync("GET/k1", Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((200, resp1)));
            _broker.WaitForResponseAsync("GET/k2", Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((200, resp2)));

            var timeout = TimeSpan.FromSeconds(1);

            var r1 = await _collapser.HandleRequestAsync(FakeRequest("k1"), "GET/k1", payload1, _broker, timeout, CancellationToken.None);
            var r2 = await _collapser.HandleRequestAsync(FakeRequest("k2"), "GET/k2", payload2, _broker, timeout, CancellationToken.None);

            Assert.That(r1.Body.SequenceEqual(resp1));
            Assert.That(r2.Body.SequenceEqual(resp2));

            await _broker.Received(1).SendRequestAsync("GET/k1", Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            await _broker.Received(1).SendRequestAsync("GET/k2", Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Collapse_ShouldAllowNewBatchAfterFirstCompletes()
        {
            var fileKey = "GET/key";
            var payload = Encoding.UTF8.GetBytes("payload");
            var firstResp = Encoding.UTF8.GetBytes("first");
            var secondResp = Encoding.UTF8.GetBytes("second");

            var tcs1 = new TaskCompletionSource<string>();

            _broker.SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
                   .Returns(tcs1.Task);
            _broker.WaitForResponseAsync(fileKey, Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult((200, firstResp)));

            var req = FakeRequest("key");
            var timeout = TimeSpan.FromSeconds(1);

            var firstTask = _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None);

            tcs1.SetResult(fileKey);

            var first = await firstTask;
            Assert.That(first.Body.SequenceEqual(firstResp));

            var tcs2 = new TaskCompletionSource<string>();
            _broker.SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
                   .Returns(tcs2.Task);
            _broker.WaitForResponseAsync(fileKey, Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult((200, secondResp)));

            var secondTask = _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None);

            tcs2.SetResult(fileKey);

            var second = await secondTask;
            Assert.That(second.Body.SequenceEqual(secondResp));

            await _broker.Received(2).SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
        }
    }
}
