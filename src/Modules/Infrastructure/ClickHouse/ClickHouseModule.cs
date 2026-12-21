using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.ClickHouse.Query;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntoChat.OS.Modules.ClickHouse;

[Module(ManifestName)]
public sealed class ClickHouseModule : DigitalBrain.Modules.Module, Host.Modules.IOsModule
{
    internal const string ManifestName = "clickhouse";
    public const string DriverProviderName = "ClickHouse";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [Need.State("clickhouse")],
        Settings: [Setting.Of<ClickHouseModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: [Secret.Named("connection-string")]);

    public static bool RequiresContainer => true;
    bool Host.Modules.IOsModule.RequiresContainer => RequiresContainer;

    public static System.Reflection.Assembly? Contracts => typeof(IClickHouse).Assembly;
    System.Reflection.Assembly? Host.Modules.IOsModule.Contracts => Contracts;
    void Host.Modules.IOsModule.ConfigureServices(IServiceCollection services, IConfiguration configuration) => ConfigureServices(services, configuration);

    public static IntegrationSchema Integration => IntegrationSchema.For("clickhouse", "ClickHouse").RequiresSecret("ConnectionString");
    public static ConnectorDefinition Connector => new("clickhouse", "ClickHouse", ["connection-string"], ["clickhouse"]) { Neurons = [typeof(IClickHouse)], Signals = [] };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<ClickHouseModuleOptions>()
            .Validate(static options => string.Equals(options.Provider, DriverProviderName, StringComparison.OrdinalIgnoreCase),
                "ClickHouse requires the module option Provider=ClickHouse.");
        services.AddHttpClient(ClickHouseClientSourceFactory.HttpClientName, static client => client.Timeout = TimeSpan.FromMinutes(2));
        services.TryAddSingleton<IntegrationClickHouseProvider>();
        services.AddSingleton<IIntegrationStartup>(static provider => provider.GetRequiredService<IntegrationClickHouseProvider>());
        services.TryAddSingleton<ClickHouseClientSourceFactory>();
        services.AddHealthChecks().AddCheck<ClickHouseHealthCheck>("clickhouse", tags: ["ready"]);
    }
}

internal sealed class ClickHouseHealthCheck(IntegrationClickHouseProvider provider, IModuleIntegrations<ClickHouseModule>? integrations = null) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (integrations is not null)
        {
            var snapshot = await integrations.Get("clickhouse").ReadAsync(cancellationToken).ConfigureAwait(false);
            if (snapshot.Status == IntegrationStatus.Unconfigured) { return HealthCheckResult.Healthy("ClickHouse integration is not configured."); }
            if (snapshot.Status != IntegrationStatus.Ready) { return HealthCheckResult.Degraded("ClickHouse integration is partially configured."); }
        }
        try
        {
            var connection = await provider.PingAsync(cancellationToken).ConfigureAwait(false);
            return connection.Connected
                ? HealthCheckResult.Healthy($"Connected to ClickHouse database '{connection.Database}'.")
                : HealthCheckResult.Unhealthy($"ClickHouse connection failed for database '{connection.Database}'.");
        }
        catch (Exception error) when (error is ClickHouseUnavailableException or InvalidOperationException)
        {
            return HealthCheckResult.Degraded("ClickHouse is unreachable.");
        }
    }
}

[GenerateSerializer, Alias("clickhouse.connection-state")]
internal sealed record ClickHouseConnectionState : ConnectionState;

[Neuron(ClickHouseNames.NeuronType, State = "clickhouse")]
internal sealed class ClickHouseNeuron(IntegrationClickHouseProvider provider, ClickHouseClientSourceFactory sources)
    : ConnectionNeuron<ClickHouseConnectionState>, IClickHouse
{
    private const int MaxTableNameLength = 255;

    public async Task<ClickHouseQueryResult> Query(ClickHouseQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (string.IsNullOrWhiteSpace(query.Sql)) { throw new ClickHouseQueryException("sql must not be blank. " + ClickHouseQueryGuard.Reason); }
        if (query.MaxRows is < 1 or > ClickHouseQuery.MaxRowsLimit) { throw new ClickHouseQueryException($"maxRows must be between 1 and {ClickHouseQuery.MaxRowsLimit}."); }
        try { ClickHouseQueryGuard.Validate(query.Sql); }
        catch (ArgumentException error) { throw new ClickHouseQueryException(error.Message); }
        return await WithProviderAsync(
            p => p.QueryAsync(query.Sql, query.MaxRows, cancellationToken),
            c => c.QueryAsync(query.Sql, query.MaxRows, cancellationToken),
            cancellationToken).ConfigureAwait(true);
    }

    public async Task<ClickHouseSchema> ReadSchema(ReadClickHouseSchema query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var table = string.IsNullOrWhiteSpace(query.Table) ? null : query.Table.Trim();
        if (table is not null && (table.Length > MaxTableNameLength || !table.All(static ch => char.IsAsciiLetterOrDigit(ch) || ch == '_')))
        {
            throw new ClickHouseQueryException("table must be a plain table name: letters, digits and underscores.");
        }
        return await WithProviderAsync(
            p => p.ReadSchemaAsync(table, cancellationToken),
            c => c.ReadSchemaAsync(table, cancellationToken),
            cancellationToken).ConfigureAwait(true);
    }

    public Task<ClickHouseConnection> ReadConnection(CancellationToken cancellationToken = default)
        => WithProviderAsync(p => p.PingAsync(cancellationToken), c => c.PingAsync(cancellationToken), cancellationToken);

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        var ping = await sources.ForConnectionString(credential.Value).PingAsync(ct).ConfigureAwait(true);
        return ping.Connected ? ConnectionProbeResult.Connected() : ConnectionProbeResult.Failing("The database did not answer.");
    }

    private Task<T> WithProviderAsync<T>(
        Func<IntegrationClickHouseProvider, Task<T>> onIntegration,
        Func<ConnectionStringClickHouseProvider, Task<T>> onConnection,
        CancellationToken ct)
    {
        if (!ConnectionKeys.Is(FullKey)) { return onIntegration(provider); }
        (string Brain, string Connector, string Connection) key;
        try { key = Key; }
        catch (ArgumentException) { throw new UnauthorizedAccessException("A canonical connection key is required."); }
        if (key.Connector != "clickhouse" || key.Brain != BrainScope.CurrentId())
        {
            throw new UnauthorizedAccessException("The connection belongs to another brain.");
        }
        return UseCredentialAsync((credential, _) => onConnection(sources.ForConnectionString(credential.Value)), ct);
    }
}
