using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Proxy.Brokers;
using Proxy.Collapse;
using System.Text;

namespace Proxy.Tests
{
    [TestFixture]
    public class CollapseTests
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
        public async Task Collapse_ShouldSendOnlyOneRequest_WhenMultipleIdentical()
        {
            var fileKey = "GET/key";
            var payload = Encoding.UTF8.GetBytes("payload");
            var resp = Encoding.UTF8.GetBytes("ok");

            var tcs = new TaskCompletionSource<string>();
            _broker.SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
                   .Returns(tcs.Task);
            _broker.WaitForResponseAsync(fileKey, Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult((200, resp)));

            var req = FakeRequest("key");
            var timeout = TimeSpan.FromSeconds(2);

            var tasks = new[]
            {
                _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None),
                _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None),
                _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None)
            };

            tcs.SetResult(fileKey);

            await Task.WhenAll(tasks);

            await _broker.Received(1).SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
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
            var timeout = TimeSpan.FromSeconds(2);

            var firstTask = _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None);

            tcs1.SetResult(fileKey);

            var first = await firstTask;
            Assert.That(first.Body.SequenceEqual(firstResp), "Первый батч должен вернуть first");

            var tcs2 = new TaskCompletionSource<string>();
            _broker.SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
                   .Returns(tcs2.Task);
            _broker.WaitForResponseAsync(fileKey, Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult((200, secondResp)));

            var secondTask = _collapser.HandleRequestAsync(req, fileKey, payload, _broker, timeout, CancellationToken.None);

            tcs2.SetResult(fileKey);

            var second = await secondTask;
            Assert.That(second.Body.SequenceEqual(secondResp), "Второй батч должен вернуть second");

            await _broker.Received(2).SendRequestAsync(fileKey, Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Collapse_ShouldForwardDifferentKeysSeparately()
        {
            var payload = Encoding.UTF8.GetBytes("payload");
            var resp1 = Encoding.UTF8.GetBytes("resp1");
            var resp2 = Encoding.UTF8.GetBytes("resp2");

            _broker.SendRequestAsync("GET/key1", Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult("GET/key1"));
            _broker.WaitForResponseAsync("GET/key1", Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult((200, resp1)));

            _broker.SendRequestAsync("GET/key2", Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult("GET/key2"));
            _broker.WaitForResponseAsync("GET/key2", Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
                   .Returns(Task.FromResult((200, resp2)));

            var timeout = TimeSpan.FromSeconds(1);

            var r1 = _collapser.HandleRequestAsync(FakeRequest("key1"), "GET/key1", payload, _broker, timeout, CancellationToken.None);
            var r2 = _collapser.HandleRequestAsync(FakeRequest("key2"), "GET/key2", payload, _broker, timeout, CancellationToken.None);

            var results = await Task.WhenAll(r1, r2);

            Assert.That(results[0].Body.SequenceEqual(resp1));
            Assert.That(results[1].Body.SequenceEqual(resp2));

            await _broker.Received(1).SendRequestAsync("GET/key1", Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            await _broker.Received(1).SendRequestAsync("GET/key2", Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
        }

    }
}
