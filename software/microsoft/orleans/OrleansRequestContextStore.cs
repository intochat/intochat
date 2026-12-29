using IntoChat.Sdk.Identity.Access;

namespace Microsoft.Software.Orleans;

internal sealed class OrleansRequestContextStore : IAmbientContextStore
{
    public static readonly OrleansRequestContextStore Instance = new();

    public object? Get(string key) => RequestContext.Get(key);
    public void Set(string key, object? value)
    {
        if (value is null) { RequestContext.Remove(key); }
        else { RequestContext.Set(key, value); }
    }
    public void Remove(string key) => RequestContext.Remove(key);
}
