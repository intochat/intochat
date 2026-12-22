using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Capabilities;
using IntoChat.OS.Capabilities.Connections;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Modules;
using IntoChat.OS.Neurons;
using IntoChat.OS.Host.Orleans;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IntoChat.OS.Host.Connections;

namespace IntoChat.OS.Kernel.Composition.Capabilities;

public static class HttpConnectionHosting
{
    public const string Id = "web";
    public const string AuthMethod = "allowed-hosts";
    public const string ClientName = "IntoChat.OS.Kernel.Http";

    public static ConnectorDefinition Connector => new(IHttpConnection.TypeName, "Web (read-only)", [AuthMethod], [])
    {
        Neurons = [typeof(IHttpRead), typeof(IHttpConnection)],
        Signals = [],
    };

    public static ModuleDescriptor Descriptor { get; } = new(
        new IntoChat.OS.Modules.Options.ModuleId(Id),
        typeof(HttpConnectionHosting),
        [typeof(HttpReadConnection)],
        [],
        [])
    {
        Provides = [Capability.Http.V1],
        Secrets = [Secret.Named(AuthMethod)],
        Connectors = [Connector],
        ConfigureServicesAction = ConfigureServices,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddEgressClient(ClientName, EgressPolicy.Public)
            .ConfigureHttpClient(static client => client.Timeout = HostBoundHttp.Timeout);
        services.TryAddSingleton<IConnectionHosts, KernelConnectionHosts>();
    }
}

[GenerateSerializer, Alias("kernel.http.connection-state")]
public sealed record HttpConnectionState : ConnectionState
{
    [Id(0)] public string[] AllowedHosts { get; set; } = [];
}

[Neuron(IHttpConnection.TypeName, State = "http")]
internal sealed class HttpReadConnection(
    IHttpClientFactory? clients = null,
    IntoChat.OS.Capabilities.Compute.ICostMeter? meter = null) : ConnectionNeuron<HttpConnectionState>, IHttpRead, IHttpConnection
{
    public Task<string[]> AllowedHosts() => Task.FromResult<string[]>([.. Snapshot.AllowedHosts]);

    public async Task<JsonElement> GetJson(string url, CancellationToken ct)
    {
        var http = Http();
        var json = await http.GetJson(Url(url), Snapshot.AllowedHosts, ct);
        await RecordMeterAsync(http.TotalBytesRead, ct);
        return json;
    }

    public async Task<string> GetText(string url, CancellationToken ct)
    {
        var http = Http();
        var text = await http.GetText(Url(url), Snapshot.AllowedHosts, ct);
        await RecordMeterAsync(http.TotalBytesRead, ct);
        return text;
    }

    private async ValueTask RecordMeterAsync(long bytesRead, CancellationToken ct)
    {
        if (meter is not null)
        {
            await meter.RecordAsync(
                IntoChat.OS.Capabilities.Compute.CostKind.Http,
                IHttpConnection.TypeName,
                bytesRead,
                "bytes",
                IntoChat.OS.Capabilities.Compute.Funding.Local,
                Guid.NewGuid().ToString("N"),
                ct).ConfigureAwait(true);
        }
    }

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
