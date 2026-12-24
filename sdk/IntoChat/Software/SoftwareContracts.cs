using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Host.Runtime;
using IntoChat.Modules;
using IntoChat.Modules.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software;

public sealed record ScreenDescriptor(
    Type ScreenType,
    string NeuronType,
    string AppName,
    string Title,
    string Description = "",
    string? Icon = null,
    string? Category = null,
    int? Dock = null,
    int LaunchMode = 0,
    bool IsStudio = false,
    Func<object?>? BundleAccessor = null);

[GenerateSerializer, Alias("software.id")]
public readonly record struct SoftwareId(
    [property: Id(0)] string Owner,
    [property: Id(1)] string Name)
{
    public string FullName => $"{Owner}/{Name}";

    public static SoftwareId Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var parts = value.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
        {
            throw new FormatException($"SoftwareId '{value}' must be formatted as '<owner>/<name>'.");
        }

        return new SoftwareId(parts[0], parts[1]);
    }

    public override string ToString() => FullName;
}

public enum SoftwareIsolation
{
    SandboxScript = 0,
    OsNativeSandbox = 1,
    DevContainer = 2,
    HostReadOnly = 3,
    HostTrusted = 4,
}

public enum SoftwareMcpTransport
{
    Stdio = 0,
    StreamableHttp = 1,
    Sse = 2,
}

public sealed record SoftwareBinary(
    string Rid,
    string UrlOrRelativePath,
    string Sha256,
    string? ExecutableRelativePath = null)
{
    public static SoftwareBinary ForRid(string rid, string urlOrRelativePath, string sha256, string? executableRelativePath = null)
        => new(rid, urlOrRelativePath, sha256, executableRelativePath);
}

public sealed record SoftwareMcp(
    SoftwareMcpTransport Transport,
    string CommandOrEndpoint,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string>? EnvironmentSecrets = null)
{
    public static SoftwareMcp Stdio(
        string command,
        IReadOnlyList<string>? arguments = null,
        IReadOnlyDictionary<string, string>? environmentSecrets = null)
        => new(SoftwareMcpTransport.Stdio, command, arguments ?? [], environmentSecrets);

    public static SoftwareMcp Http(
        string endpointUrl,
        IReadOnlyDictionary<string, string>? environmentSecrets = null)
        => new(SoftwareMcpTransport.StreamableHttp, endpointUrl, [], environmentSecrets);
}

public sealed record SoftwareEndpoint(
    string Name,
    int TargetPort,
    int? HostPort = null,
    string Scheme = "http");

public sealed record SoftwareVolume(
    string Name,
    string TargetPath,
    bool ReadOnly = false);

public sealed record SoftwareMount(
    string SourcePath,
    string TargetPath,
    bool ReadOnly = false);

public sealed record SoftwareWebBundle(
    string ReleaseZipUrl,
    string? Sha256 = null,
    string? StaticPathPrefix = null);

public sealed record SoftwareWebAsset(
    Stream Content,
    string? ContentEncoding = null);

public interface ISoftwareWebBundleHost
{
    Task<string?> ReadIndexHtmlAsync(SoftwareDescriptor software, CancellationToken ct = default);

    Task<SoftwareWebAsset?> OpenAssetAsync(
        SoftwareDescriptor software,
        string assetPath,
        string? acceptEncoding,
        CancellationToken ct = default);
}

public sealed record SoftwareHosting(
    string? ResourceName = null,
    string? IconName = null,
    IReadOnlyList<string>? Arguments = null,
    IReadOnlyList<SoftwareEndpoint>? Endpoints = null,
    IReadOnlyList<SoftwareVolume>? Volumes = null,
    IReadOnlyList<SoftwareMount>? BindMounts = null,
    IReadOnlyDictionary<string, string>? Environment = null,
    IReadOnlyList<string>? ContainerRuntimeArgs = null,
    bool ExplicitStart = false,
    bool MountLinuxCgroup = false,
    SoftwareWebBundle? WebBundle = null,
    string? OptionsSection = null);

public sealed record SoftwareDescriptor(
    SoftwareId Id,
    string Version)
{
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public SoftwareIsolation Isolation { get; init; } = SoftwareIsolation.SandboxScript;
    public bool AllowOsNativeFallback { get; init; } = true;
    public string? OciImage { get; init; }
    public SoftwareHosting? Hosting { get; init; }
    public IReadOnlyList<SoftwareBinary> Binaries { get; init; } = [];
    public SoftwareMcp? Mcp { get; init; }
    public IReadOnlyList<string> ProvidesNeuronAliases { get; init; } = [];
    public IReadOnlyList<SoftwareId> Requires { get; init; } = [];
    public IReadOnlyList<SoftwareId> BuildRequires { get; init; } = [];
    public IReadOnlyList<SoftwareId> Extends { get; init; } = [];
    public IntoChat.Sdk.Wire.SoftwareCategory Category { get; init; } = IntoChat.Sdk.Wire.SoftwareCategory.App;
    public IntoChat.Sdk.Wire.SoftwareDeliveryKind Delivery { get; init; } = IntoChat.Sdk.Wire.SoftwareDeliveryKind.BuiltIn;
    public IReadOnlyList<string> RequiredCapabilities { get; init; } = [];
    public IReadOnlyList<string> ProvidedCapabilities { get; init; } = [];
    public IReadOnlyList<string> Scripts { get; init; } = [];
    public IReadOnlyList<string> Knowledge { get; init; } = [];
    public IReadOnlyList<string> AllowedEgressSniHosts { get; init; } = [];
    public string? MerkleRootCid { get; init; }
    public string? PublisherEd25519Signature { get; init; }

    [JsonIgnore]
    public Type? SoftwareType { get; init; }

    [JsonIgnore]
    public Action<IServiceCollection, IConfiguration>? ConfigureServicesAction { get; init; }

    [JsonIgnore]
    public IReadOnlyList<Type> NeuronTypes { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<IBrainTopologySeed> TopologySeeds { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<ScreenDescriptor> Screens { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<CapabilityId> Provides { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<CapabilityId> RequiresCapabilities { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<Need> Needs { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<Setting> Settings { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<Secret> Secrets { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<PrivilegedGrant> Privileged { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<IntegrationSchema> Integrations { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<ConnectorDefinition> Connectors { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<string> SubModuleIds { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyDictionary<string, IReadOnlyList<Secret>> ScopedSecrets { get; init; }
        = new Dictionary<string, IReadOnlyList<Secret>>(StringComparer.Ordinal);

    [JsonIgnore]
    public Assembly? ContractsAssembly { get; init; }

    [JsonIgnore]
    public bool RequiresContainer { get; init; }

    [JsonIgnore]
    public int Order { get; init; }

    [JsonIgnore]
    public Func<string?, bool>? LoadsUnder { get; init; }

    [JsonIgnore]
    public ModuleId RuntimeId => new(Id.Name);

    public bool SupportsTopology(string? topology) => LoadsUnder is null || LoadsUnder(topology);

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ConfigureServicesAction?.Invoke(services, configuration);
    }

    public bool OwnsId(string id)
        => string.Equals(Id.Name, id, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Id.FullName, id, StringComparison.OrdinalIgnoreCase)
            || SubModuleIds.Any(sub => string.Equals(sub, id, StringComparison.OrdinalIgnoreCase));

    public SoftwareManifest ToManifest() => new(Id, Version)
    {
        Title = Title,
        Description = Description,
        Isolation = Isolation,
        AllowOsNativeFallback = AllowOsNativeFallback,
        Category = Category,
        Delivery = Delivery,
        OciImage = OciImage,
        Hosting = Hosting,
        Binaries = Binaries,
        Mcp = Mcp,
        ProvidesNeuronAliases = ProvidesNeuronAliases,
        Requires = Requires,
        BuildRequires = BuildRequires,
        Extends = Extends,
        RequiredCapabilities = RequiredCapabilities,
        ProvidedCapabilities = ProvidedCapabilities,
        Scripts = Scripts,
        Knowledge = Knowledge,
        AllowedEgressSniHosts = AllowedEgressSniHosts,
        Secrets = Secrets.Select(static s => new IntoChat.Secrets.SecretDeclaration(s.Name, s.Name)).ToArray(),
        MerkleRootCid = MerkleRootCid,
        PublisherEd25519Signature = PublisherEd25519Signature,
    };
}

public static class SoftwareDescriptorResolver
{
    public static SoftwareDescriptor Resolve<TSoftware>() where TSoftware : ISoftware
    {
        var descriptor = TSoftware.Descriptor;
        ValidateUniqueCapabilities(descriptor.Provides, $"Software '{descriptor.Id}' ({typeof(TSoftware).FullName}) Provides");
        ValidateUniqueCapabilities(descriptor.RequiresCapabilities, $"Software '{descriptor.Id}' ({typeof(TSoftware).FullName}) RequiresCapabilities");
        return descriptor;
    }

    private static void ValidateUniqueCapabilities(IReadOnlyList<CapabilityId> ids, string where)
    {
        var seen = new HashSet<CapabilityId>();
        foreach (var id in ids)
        {
            if (!seen.Add(id))
            {
                throw new InvalidDataException($"{where} lists capability {id} more than once.");
            }
        }
    }
}

[GenerateSerializer, Alias("software.override")]
public sealed record SoftwareOverride(
    [property: Id(0)] SoftwareId Id,
    [property: Id(1)] bool Enabled = true,
    [property: Id(2)] IReadOnlyList<string>? ExtraArguments = null,
    [property: Id(3)] IReadOnlyDictionary<string, string>? SecretBindings = null,
    [property: Id(4)] SoftwareIsolation? IsolationOverride = null,
    [property: Id(5)] IReadOnlyDictionary<string, string>? Settings = null);

public interface ISoftwareOverride
{
    Task<SoftwareOverride> Read();
    Task<SoftwareOverride> Apply(SoftwareOverride next);
}

public sealed record SoftwareOverrideChanged(SoftwareId Id) : Signal;

[GenerateSerializer, Alias("software.brain-entry")]
public sealed record BrainSoftwareEntry(
    [property: Id(0)] SoftwareId Id,
    [property: Id(1)] string Version,
    [property: Id(2)] string? MerkleRootCid,
    [property: Id(3)] SoftwareOverride Override,
    [property: Id(4)] DateTimeOffset InstalledAt);

[IntoChat.Signal("software.installed")]
public sealed record SoftwareInstalled(SoftwareId Id, string Version, string? MerkleRootCid) : Signal;

[IntoChat.Signal("software.uninstalled")]
public sealed record SoftwareUninstalled(SoftwareId Id) : Signal;

public interface IBrainSoftware
{
    Task<BrainSoftwareEntry[]> ListAsync(CancellationToken ct = default);
    Task<BrainSoftwareEntry?> GetAsync(SoftwareId id, CancellationToken ct = default);
    Task<BrainSoftwareEntry> InstallAsync(SoftwareId id, SoftwareOverride? @override = null, CancellationToken ct = default);
    Task<bool> UninstallAsync(SoftwareId id, CancellationToken ct = default);
    Task<BrainSoftwareEntry> ApplyOverrideAsync(SoftwareOverride next, CancellationToken ct = default);
}

public sealed record SettingsNavigationRequested(string Route) : Signal;

public interface ISoftware
{
    static abstract SoftwareDescriptor Descriptor { get; }

    static virtual SoftwareDescriptor Manifest => TFallbackDescriptor();

    static virtual void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    private static SoftwareDescriptor TFallbackDescriptor()
        => throw new NotSupportedException("Access TSoftware.Descriptor statically.");
}

public interface ISoftware<TOptions> : ISoftware
    where TOptions : class, new()
{
    static virtual string OptionsSection
        => $"IntoChatOS:Modules:{typeof(TOptions).Name.Replace("Options", string.Empty, StringComparison.Ordinal).ToLowerInvariant()}:Options";

    static virtual void ValidateOptions(OptionsBuilder<TOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = options.ValidateOnStart();
    }
}

public static class SoftwareServiceCollectionExtensions
{
    public static IServiceCollection AddSoftware<TSoftware>(this IServiceCollection services, IConfiguration configuration)
        where TSoftware : ISoftware
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var descriptor = TSoftware.Descriptor;
        services.AddSingleton(descriptor);
        foreach (var seed in descriptor.TopologySeeds)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IBrainTopologySeed), seed));
        }

        TSoftware.ConfigureServices(services, configuration);
        descriptor.ConfigureServices(services, configuration);
        return services;
    }

    public static IServiceCollection AddSoftware<TSoftware, TOptions>(this IServiceCollection services, IConfiguration configuration)
        where TSoftware : ISoftware<TOptions>
        where TOptions : class, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var optionsBuilder = services.AddOptions<TOptions>();
        TSoftware.ValidateOptions(optionsBuilder);
        return services.AddSoftware<TSoftware>(configuration);
    }
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SoftwarePackageAttribute(string owner, string name, string version) : Attribute
{
    public string Owner { get; } = owner;
    public string Name { get; } = name;
    public string Version { get; } = version;
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(SoftwareManifest))]
[JsonSerializable(typeof(IntoChat.Secrets.SecretDeclaration))]
[JsonSerializable(typeof(IReadOnlyList<SoftwareManifest>))]
[JsonSerializable(typeof(SoftwareDescriptor))]
[JsonSerializable(typeof(SoftwareHosting))]
[JsonSerializable(typeof(SoftwareWebBundle))]
[JsonSerializable(typeof(SoftwareEndpoint))]
[JsonSerializable(typeof(SoftwareVolume))]
[JsonSerializable(typeof(SoftwareMount))]
[JsonSerializable(typeof(SoftwareOverride))]
[JsonSerializable(typeof(BrainSoftwareEntry))]
[JsonSerializable(typeof(BrainSoftwareEntry[]))]
[JsonSerializable(typeof(SoftwareInstalled))]
[JsonSerializable(typeof(SoftwareUninstalled))]
[JsonSerializable(typeof(IReadOnlyList<SoftwareDescriptor>))]
public partial class SoftwareManifestJsonContext : JsonSerializerContext;

public static class SoftwareManifestCodec
{
    public static string SerializeManifest(SoftwareManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.Serialize(manifest, SoftwareManifestJsonContext.Default.SoftwareManifest);
    }

    public static SoftwareManifest DeserializeManifest(ReadOnlySpan<byte> utf8Json)
        => JsonSerializer.Deserialize(utf8Json, SoftwareManifestJsonContext.Default.SoftwareManifest)
            ?? throw new InvalidDataException("Invalid SoftwareManifest JSON.");

    public static string SerializeDescriptor(SoftwareDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return JsonSerializer.Serialize(descriptor, SoftwareManifestJsonContext.Default.SoftwareDescriptor);
    }

    public static SoftwareDescriptor DeserializeDescriptor(ReadOnlySpan<byte> utf8Json)
        => JsonSerializer.Deserialize(utf8Json, SoftwareManifestJsonContext.Default.SoftwareDescriptor)
            ?? throw new InvalidDataException("Invalid SoftwareDescriptor manifest JSON.");

    public static SoftwareDescriptor ApplyOverride(SoftwareDescriptor baseDescriptor, SoftwareOverride? @override)
    {
        ArgumentNullException.ThrowIfNull(baseDescriptor);
        if (@override is null)
        {
            return baseDescriptor;
        }

        var mcp = baseDescriptor.Mcp;
        if (mcp is not null && (@override.ExtraArguments is { Count: > 0 } || @override.SecretBindings is { Count: > 0 }))
        {
            var mergedArgs = @override.ExtraArguments is { Count: > 0 } extra
                ? [.. mcp.Arguments, .. extra]
                : mcp.Arguments;
            var mergedSecrets = new Dictionary<string, string>(StringComparer.Ordinal);
            if (mcp.EnvironmentSecrets is not null)
            {
                foreach (var (k, v) in mcp.EnvironmentSecrets) { mergedSecrets[k] = v; }
            }

            if (@override.SecretBindings is not null)
            {
                foreach (var (k, v) in @override.SecretBindings) { mergedSecrets[k] = v; }
            }

            mcp = mcp with { Arguments = mergedArgs, EnvironmentSecrets = mergedSecrets };
        }

        return baseDescriptor with
        {
            Isolation = @override.IsolationOverride ?? baseDescriptor.Isolation,
            Mcp = mcp,
        };
    }
}
