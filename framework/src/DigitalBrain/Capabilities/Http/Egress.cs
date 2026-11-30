using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Capabilities.Http;

public static class Egress
{
    // The one outbound handler: no redirect followed (a hop could lead inward, and a key or token may ride on every request),
    // no proxy (the vetted address is the one connected to), and every connection vetted against the policy.
    public static SocketsHttpHandler Handler(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(host);
        var connect = new VettedConnect(resolve ?? VettedConnect.Dns, policy.ReachesLoopback(host), policy.Reach == EgressReach.FixedHosts ? policy.Hosts : null);
        return new() { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = connect.Connect };
    }

    // An IEgress for code that runs without the service container (a static helper, a fallback): every name gets a client over
    // one shared handler of this policy. Hold it; it owns that handler's connection pool.
    public static IEgress Standalone(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(host);
        return new StandaloneEgress(new Lazy<SocketsHttpHandler>(() => Handler(policy, host, resolve)));
    }

    // A client that owns a handler of this policy, for one long-lived holder that disposes it.
    public static HttpClient OwnedClient(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
        => new(Handler(policy, host, resolve), disposeHandler: true);

    // Public addresses of a hosted process: the fail-closed fallback.
    public static IEgress PublicOnly { get; } = Standalone(EgressPolicy.Public, EgressHost.Hosted);

    // Declares a named outbound client and its policy. The client is then taken from IEgress (or from IHttpClientFactory by the
    // same name); one name has one policy.
    public static IHttpClientBuilder AddEgressClient(this IServiceCollection services, string name, EgressPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return services.AddHttpClient(name).WithEgress(policy);
    }

    // Puts a client already registered under its name (a metered one) under an egress policy.
    public static IHttpClientBuilder WithEgress(this IHttpClientBuilder builder, EgressPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(policy);
        var declared = builder.Services
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<EgressDeclaration>()
            .FirstOrDefault(declaration => declaration.Name == builder.Name);
        if (declared is not null)
        {
            if (declared.Policy.ToString() != policy.ToString())
            {
                throw new InvalidOperationException($"The egress client '{builder.Name}' is already declared {declared.Policy}; one name has one policy.");
            }

            return builder;
        }

        builder.Services.AddSingleton(new EgressDeclaration(builder.Name, policy));
        builder.Services.TryAddSingleton<IEgress, DeclaredEgress>();
        return builder.ConfigurePrimaryHttpMessageHandler(services => Handler(policy, services.GetService<EgressHost>() ?? EgressHost.Hosted));
    }

    // Says once where the process runs; the first registration wins.
    public static IServiceCollection AddEgressHost(this IServiceCollection services, bool loopbackReachable)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(loopbackReachable ? EgressHost.OwnMachine : EgressHost.Hosted);
        return services;
    }

    private sealed class DeclaredEgress(IHttpClientFactory clients, IEnumerable<EgressDeclaration> declarations) : IEgress
    {
        private readonly HashSet<string> _names = declarations.Select(declaration => declaration.Name).ToHashSet(StringComparer.Ordinal);

        public HttpClient Client(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return _names.Contains(name)
                ? clients.CreateClient(name)
                : throw new InvalidOperationException($"No egress client '{name}' is declared; declare it with AddEgressClient and an EgressPolicy.");
        }
    }

    private sealed class StandaloneEgress(Lazy<SocketsHttpHandler> handler) : IEgress
    {
        public HttpClient Client(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return new(handler.Value, disposeHandler: false);
        }
    }
}
