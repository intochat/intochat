using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Http;
using IntoChat.Host.Orleans;
using IntoChat.Invocation;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IntoChat.Host.Connections;

namespace IntoChat.Kernel.Composition.Capabilities;

public static class HttpConnectionHosting
{
    public const string Id = "web";
    public const string AuthMethod = "allowed-hosts";
    public const string ClientName = "IntoChat.Kernel.Http";

    public static ConnectorDefinition Connector => new(IHttpConnection.TypeName, "Web (read-only)", [AuthMethod], [])
    {
        Neurons = [typeof(IHttpRead), typeof(IHttpConnection)],
        Signals = [],
    };

    public static SoftwareDescriptor Descriptor { get; } = new SoftwareDescriptor(new SoftwareId("intochat", Id), "1.0.0")
    {
        SoftwareType = typeof(HttpConnectionHosting),
        ConfigureServicesAction = ConfigureServices,
        Provides = [Capability.Http.V1],
        Secrets = [new IntoChat.Secrets.SecretDeclaration(AuthMethod, AuthMethod)],
    }.WithConnectors(Connector);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddEgressClient(ClientName, EgressPolicy.Public)
            .ConfigureHttpClient(static client => client.Timeout = HostBoundHttp.Timeout);
        services.TryAddSingleton<IConnectionHosts, KernelConnectionHosts>();
    }
}

public sealed record HttpConnectionState : ConnectionState
{
    public string[] AllowedHosts { get; set; } = [];
}

internal static class HttpReadConnectionBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IHttpRead>(
            IHttpConnection.TypeName,
            static (sp, id) => new HttpReadConnection(id, sp, sp.GetService<IHttpClientFactory>()));
        ContractGrainBridge.RegisterStateless<IHttpConnection>(
            IHttpConnection.TypeName,
            static (sp, id) => new HttpReadConnection(id, sp, sp.GetService<IHttpClientFactory>()));
    }
}

internal sealed class HttpReadConnection(
    NeuronId id,
    IServiceProvider services,
    IHttpClientFactory? clients = null) : OsConnectionServiceBase<HttpConnectionState>(id, services, "http"), IHttpRead, IHttpConnection
{
    public Task<string[]> AllowedHosts() => Task.FromResult<string[]>([.. Snapshot.AllowedHosts]);

    public async Task<JsonElement> GetJson(string url, CancellationToken ct)
        => await Http().GetJson(Url(url), Snapshot.AllowedHosts, ct);

    public async Task<string> GetText(string url, CancellationToken ct)
        => await Http().GetText(Url(url), Snapshot.AllowedHosts, ct);

    protected override async Task OnConnectedAsync()
    {
        string[] hosts = [];
        await UseCredentialAsync((credential, _) => { hosts = IConnectionHosts.Parse(credential.Value); return Task.FromResult(hosts.Length); }, CancellationToken.None);
        await SaveQuietly(Snapshot with { AllowedHosts = hosts });
    }

    protected override Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
        => Task.FromResult(IConnectionHosts.Parse(credential.Value).Length > 0
            ? ConnectionProbeResult.Connected($"Reads {string.Join(", ", IConnectionHosts.Parse(credential.Value))}.")
            : ConnectionProbeResult.Failing("The allow-list names no host."));

    private static readonly HttpClient FallbackClient = HostBoundHttp.Fallback();

    private HostBoundHttp Http() => new(clients?.CreateClient(HttpConnectionHosting.ClientName) ?? FallbackClient);

    private static Uri Url(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var parsed) ? parsed : throw new HostNotAllowedException(url);
}

internal sealed class KernelConnectionHosts(IServiceProvider plain) : IConnectionHosts
{
    public async Task<IReadOnlyList<string>?> AllowedHosts(BrainId brain, string connectionKey, CancellationToken ct)
    {
        if (!ConnectionKeys.Is(connectionKey)) { return null; }
        var (owner, connector, _) = ConnectionKeys.Parse(connectionKey);
        if (owner != brain.Value || connector != IHttpConnection.TypeName) { return null; }
        return await SiloNeurons.Get<IHttpConnection>(plain, ConnectionGrains.IdFor(connectionKey)).AllowedHosts().WaitAsync(ct).ConfigureAwait(false);
    }
}
