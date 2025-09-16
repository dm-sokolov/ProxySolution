namespace Proxy.Collapse
{
    public interface ICollapseKeyProvider
    {
        string GetCollapseKey(HttpRequest request);
    }
}
