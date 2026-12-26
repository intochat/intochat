namespace IntoChat.Sdk.Identity.Access;

public interface IHostNeuronTypeResolver
{
    Type? ResolveClass(string contractOrType);
}

public interface IAmbientContextStore
{
    object? Get(string key);
    void Set(string key, object? value);
    void Remove(string key);
}

public static class HostAmbientContext
{
    public static IAmbientContextStore Store { get; set; } = AsyncLocalAmbientContextStore.Instance;

    private sealed class AsyncLocalAmbientContextStore : IAmbientContextStore
    {
        public static readonly AsyncLocalAmbientContextStore Instance = new();
        private static readonly AsyncLocal<System.Collections.Immutable.ImmutableDictionary<string, object?>?> Values = new();

        public object? Get(string key)
            => Values.Value is { } dict && dict.TryGetValue(key, out var value) ? value : null;

        public void Set(string key, object? value)
            => Values.Value = (Values.Value ?? System.Collections.Immutable.ImmutableDictionary<string, object?>.Empty).SetItem(key, value);

        public void Remove(string key)
        {
            if (Values.Value is { } dict && dict.ContainsKey(key))
            {
                Values.Value = dict.Remove(key);
            }
        }
    }
}

public sealed class HostCallerWire
{
    public const byte ActorPerson = 0;
    public const byte ActorAgent = 1;
    public const byte ActorApp = 2;
    public const byte ActorModule = 3;
    public const byte ActorScheduler = 4;
    public const byte ActorKernel = 5;

    public byte Actor;
    public string? Principal;
    public string? Account;
    public string? Name;
    public string Brain = string.Empty;
    public string? Conversation;
    public string? Via;
    public bool Inside;
    public string? Component;

    public const byte AgencyDirect = 0;
    public const byte AgencyOwnerSurface = 1;
    public const byte AgencyDelegated = 2;
    public const byte AgencyApp = 3;
    public const byte AgencyPlatform = 4;

    public byte Standing;
    public byte? Agency;
    public string? AgencyName;
    public bool AgencyOwnerPresentOrigin;
    public bool RemoteVerified;

    public HostCallerWire Clone() => (HostCallerWire)MemberwiseClone();
}

public static class HostInProcessCallerScope
{
    private const string RequestContextKey = "db.internal.inprocess_scope";
    private const string EdgeRequestContextKey = "db.internal.edge_scope";
    private static readonly string ProcessSecretToken = Guid.NewGuid().ToString("N");
    private static readonly string EdgeSecretToken = Guid.NewGuid().ToString("N");
    private static readonly AsyncLocal<bool> LocalActive = new();
    private static readonly AsyncLocal<bool> LocalEdgeActive = new();

    public static bool IsActive => string.Equals(HostAmbientContext.Store.Get(RequestContextKey) as string, ProcessSecretToken, StringComparison.Ordinal);

    public static bool IsEdgeActive => IsActive
        || string.Equals(HostAmbientContext.Store.Get(EdgeRequestContextKey) as string, EdgeSecretToken, StringComparison.Ordinal);

    public static IDisposable Enter()
    {
        var prior = HostAmbientContext.Store.Get(RequestContextKey);
        var priorLocal = LocalActive.Value;
        HostAmbientContext.Store.Set(RequestContextKey, ProcessSecretToken);
        LocalActive.Value = true;
        return new Scope(RequestContextKey, prior, LocalActive, priorLocal);
    }

    public static IDisposable EnterEdge()
    {
        var prior = HostAmbientContext.Store.Get(EdgeRequestContextKey);
        var priorLocal = LocalEdgeActive.Value;
        HostAmbientContext.Store.Set(EdgeRequestContextKey, EdgeSecretToken);
        LocalEdgeActive.Value = true;
        return new Scope(EdgeRequestContextKey, prior, LocalEdgeActive, priorLocal);
    }

    private sealed class Scope(string key, object? prior, AsyncLocal<bool> local, bool priorLocal) : IDisposable
    {
        public void Dispose()
        {
            if (prior is null) { HostAmbientContext.Store.Remove(key); }
            else { HostAmbientContext.Store.Set(key, prior); }
            local.Value = priorLocal;
        }
    }
}
