#if INTOCHAT_OS_AZURE_STORAGE
using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Journaling;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Azure;

public sealed class CloudProfile : ITopologyProfile, IRuntimeOptionsHolder
{
    private readonly HashSet<string> _reserved;
    private readonly RuntimeOptions _options;
    private readonly Action<IConfigurationBuilder, Uri>? _keyVaultSource;

    public CloudProfile() : this(RuntimeOptions.Default, null) { }

    public CloudProfile(Action<IConfigurationBuilder, Uri>? keyVaultSource) : this(RuntimeOptions.Default, keyVaultSource) { }

    public CloudProfile(RuntimeOptions options, Action<IConfigurationBuilder, Uri>? keyVaultSource)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _keyVaultSource = keyVaultSource;
        _reserved = new(StringComparer.OrdinalIgnoreCase) { _options.PlatformGrainStorage };
        Services = ServicesFor(_options);
    }

    public static IReadOnlyList<string> AzureResourceKinds { get; } =
        ["Microsoft.Storage/storageAccounts", "Microsoft.KeyVault/vaults", "Microsoft.App/managedEnvironments"];

    public RuntimeOptions Options => _options;
    public Topology Topology => Topology.Cloud;

    public static Bindings CloudBindings { get; } = new(
        ClusteringBinding.AzureTable,
        GrainStoreBinding.AzureBlob,
        RemindersBinding.AzureTable,
        SecretsBinding.KeyVault,
        HttpBinding.Direct,
        SandboxBinding.HostedContainer,
        ModelBinding.ConfiguredEndpoint,
        UiBinding.HostedWeb)
    { ClusterStore = ClusterStoreBinding.HostBound };

    public Bindings Bindings => CloudBindings;
    public static Services CloudServices { get; } = ServicesFor(RuntimeOptions.Default);

    public static Services ServicesFor(RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new(
            [
                new ServiceProcess("os", options.OsImage, [TopologyContext.DefaultSiloPort, LocalProfile.HttpPort], [],
                    [EnvironmentName(options.TopologyKey), EnvironmentName(options.CloudStorageKey),
                     EnvironmentName(options.CloudKeyVaultKey), "AZURE_CLIENT_ID"]),
                new ServiceProcess("os-sandbox", options.SandboxImage, [], [], []),
            ],
            AzureResourceKinds);
    }

    public Services Services { get; }
    public IReadOnlyDictionary<string, string?> Defaults { get; } = new Dictionary<string, string?>();

    public IEnumerable<TopologyIssue> Validate(IConfiguration configuration, IReadOnlyList<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(modules);
        var issues = new List<TopologyIssue>();
        if (CloudStorageAccount.TryParse(configuration[_options.CloudStorageKey], out var storage, _options) is null) { issues.Add(storage!); }
        var vaultValue = configuration[_options.CloudKeyVaultKey];
        if (!string.IsNullOrWhiteSpace(vaultValue) && KeyVault(vaultValue, out var vault, _options) is null) { issues.Add(vault!); }
        foreach (var module in modules)
        {
            foreach (var need in module.Needs.Where(n => n.Kind == NeedKind.State && n.Name is not null && _reserved.Contains(n.Name)))
            {
                issues.Add(new TopologyIssue($"module {module.Id ?? "(unnamed)"}",
                    $"grain store {need.Name} is reserved by the runtime; choose another name."));
            }
        }
        return issues;
    }

    public static Uri? KeyVault(string? value, out TopologyIssue? issue, RuntimeOptions? options = null)
    {
        var key = (options ?? RuntimeOptions.Default).CloudKeyVaultKey;
        issue = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            issue = new TopologyIssue(key, "is required on Topology=cloud (https://<vault>.vault.azure.net/).");
            return null;
        }
        if (Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps) { return uri; }
        issue = new TopologyIssue(key, "must be an absolute https URI.");
        return null;
    }

    public void ConfigureConfiguration(IConfigurationBuilder builder, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(context.Configuration[_options.CloudKeyVaultKey]))
        {
            _ = builder.Add(new MachineKeyConfigurationSource(context.Home, context.Configuration, options: _options));
            return;
        }

        var vault = KeyVault(context.Configuration[_options.CloudKeyVaultKey], out var issue, _options)
            ?? throw new InvalidOperationException($"{issue!.Key}: {issue.Message}");
        if (_keyVaultSource is { } replace) { replace(builder, vault); }
        else { _ = builder.AddAzureKeyVault(vault, CloudStorageAccount.Credential()); }
    }

    public void ConfigureSilo(ISiloBuilder silo, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(context);
        var account = CloudStorageAccount.Parse(context.Configuration[_options.CloudStorageKey], _options);
        silo.Services.TryAddSingleton(account);
        ConfigureClustering(silo, context, account);
        _ = silo.UseAzureTableReminderService(options => options.Configure(o => o.TableServiceClient = account.Tables()));
        ConfigureBlobStores(silo, context, account);
        _ = silo.AddAzureBlobJournalStorage(options =>
        {
            options.ContainerName = $"{_options.GrainStateContainer}-wal";
            options.BlobServiceClient = account.Blobs();
        });
        _ = silo.Services.AddKeyedSingleton<IGrainStorage>(_options.ClusterGrainStorage, new UnregisteredClusterStorage());
    }

    private static void ConfigureClustering(ISiloBuilder silo, TopologyContext context, CloudStorageAccount account)
    {
        if (context.GatewayPort == TopologyContext.NoGateway)
        {
            _ = silo.UseLocalhostClustering(context.SiloPort, TopologyContext.NoGateway);
            return;
        }

        _ = silo.Configure<EndpointOptions>(options =>
        {
            options.SiloPort = context.SiloPort;
            options.GatewayPort = context.GatewayPort;
        });
        _ = silo.UseAzureStorageClustering(options => options.Configure(o => o.TableServiceClient = account.Tables()));
    }

    private void ConfigureBlobStores(ISiloBuilder silo, TopologyContext context, CloudStorageAccount account)
    {
        var stores = new List<string> { _options.PlatformGrainStorage };
        stores.AddRange(context.Modules.SelectMany(m => m.Needs)
            .Where(n => n.Kind == NeedKind.State && n.Name is not null && n.Name != _options.ClusterGrainStorage && !_reserved.Contains(n.Name))
            .Select(n => n.Name!));
        foreach (var name in stores.Distinct(StringComparer.Ordinal))
        {
            _ = silo.AddAzureBlobGrainStorage(name, options => options.Configure(o =>
            {
                o.BlobServiceClient = account.Blobs();
                o.ContainerName = _options.GrainStateContainer;
            }));
        }
    }

    public void ConfigureServices(IServiceCollection services, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(context);
        var account = CloudStorageAccount.Parse(context.Configuration[_options.CloudStorageKey], _options);
        services.TryAddSingleton(account);
        services.TryAddSingleton(TimeProvider.System);
    }

    private static string EnvironmentName(string key) => key.Replace(":", "__", StringComparison.Ordinal);
}
#else
using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans.Azure;

public sealed class CloudProfile : ITopologyProfile, IRuntimeOptionsHolder
{
    private readonly RuntimeOptions _options;

    public CloudProfile() : this(RuntimeOptions.Default, null) { }

    public CloudProfile(Action<IConfigurationBuilder, Uri>? keyVaultSource) : this(RuntimeOptions.Default, keyVaultSource) { }

    public CloudProfile(RuntimeOptions options, Action<IConfigurationBuilder, Uri>? keyVaultSource)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _ = keyVaultSource;
        Services = new([], []);
    }

    public RuntimeOptions Options => _options;
    public Topology Topology => Topology.Cloud;
    public Bindings Bindings => new(
        ClusteringBinding.AzureTable, GrainStoreBinding.AzureBlob, RemindersBinding.AzureTable, SecretsBinding.KeyVault,
        HttpBinding.Direct, SandboxBinding.HostedContainer, ModelBinding.ConfiguredEndpoint, UiBinding.HostedWeb)
    { ClusterStore = ClusterStoreBinding.HostBound };
    public Services Services { get; }
    public IReadOnlyDictionary<string, string?> Defaults { get; } = new Dictionary<string, string?>();

    public IEnumerable<TopologyIssue> Validate(IConfiguration configuration, IReadOnlyList<ModuleManifest> modules)
        => [new TopologyIssue(_options.TopologyKey, "Cloud topology requires IntoChatOSBundleAzureStorage=true.")];

    public void ConfigureConfiguration(IConfigurationBuilder builder, TopologyContext context)
        => throw new PlatformNotSupportedException("Azure cloud storage is excluded from this build (IntoChatOSBundleAzureStorage=false).");

    public void ConfigureSilo(ISiloBuilder silo, TopologyContext context)
        => throw new PlatformNotSupportedException("Azure cloud storage is excluded from this build (IntoChatOSBundleAzureStorage=false).");

    public void ConfigureServices(IServiceCollection services, TopologyContext context)
        => throw new PlatformNotSupportedException("Azure cloud storage is excluded from this build (IntoChatOSBundleAzureStorage=false).");
}
#endif
