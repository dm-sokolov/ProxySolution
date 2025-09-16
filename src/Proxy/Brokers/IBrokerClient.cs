namespace Proxy.Brokers
{
    public interface IBrokerClient
    {
        Task<string> SendRequestAsync(string requestKey, byte[] payload, CancellationToken ct);
        Task<(int StatusCode, byte[] Body)> WaitForResponseAsync(string requestKey, TimeSpan timeout, CancellationToken ct);
    }
}
