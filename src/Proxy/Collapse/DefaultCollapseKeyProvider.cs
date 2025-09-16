namespace Proxy.Collapse
{
    public class DefaultCollapseKeyProvider : ICollapseKeyProvider
    {
        public string GetCollapseKey(HttpRequest request) => request.Method + request.Path;
    }
}
