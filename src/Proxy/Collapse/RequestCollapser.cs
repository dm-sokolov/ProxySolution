using Proxy.Brokers;
using System.Collections.Concurrent;

namespace Proxy.Collapse
{
    public class RequestCollapser
    {
        private readonly ILogger<RequestCollapser> _logger;
        private readonly ConcurrentDictionary<string, Lazy<Task<(int, byte[])>>> _pending = new();
        private readonly ICollapseKeyProvider _keyProvider;

        public RequestCollapser(ICollapseKeyProvider keyProvider, ILogger<RequestCollapser> logger)
        {
            _keyProvider = keyProvider ?? throw new ArgumentNullException(nameof(keyProvider));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public Task<(int StatusCode, byte[] Body)> HandleRequestAsync(
            HttpRequest request,
            string fileKey,
            byte[] payload,
            IBrokerClient broker,
            TimeSpan timeout,
            CancellationToken ct)
        {
            var collapseKey = _keyProvider.GetCollapseKey(request);

            while (true)
            {
                if (_pending.TryGetValue(collapseKey, out var existing))
                    return existing.Value;

                var lazy = new Lazy<Task<(int, byte[])>>(
                    () => RunAndRemoveAsync(collapseKey, fileKey, payload, broker, timeout, ct),
                    LazyThreadSafetyMode.ExecutionAndPublication);

                if (_pending.TryAdd(collapseKey, lazy))
                    return lazy.Value;
            }
        }

        private async Task<(int, byte[])> RunAndRemoveAsync(
            string collapseKey,
            string fileKey,
            byte[] payload,
            IBrokerClient broker,
            TimeSpan timeout,
            CancellationToken ct)
        {
            try
            {
                _logger.LogInformation("Отправка запроса брокеру. CollapseKey={CollapseKey}", collapseKey);

                await broker.SendRequestAsync(fileKey, payload, ct).ConfigureAwait(false);
                var resp = await broker.WaitForResponseAsync(fileKey, timeout, ct).ConfigureAwait(false);
                return resp;
            }
            finally
            {
                _pending.TryRemove(collapseKey, out _);
            }
        }
    }
}
