using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Capabilities;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Software;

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

public enum SoftwareCategory
{
    System = 0,
    App = 1,
    KnowledgePack = 2,
    Skill = 3,
    Storage = 4,
    Network = 5,
    Toolchain = 6,
}

public enum SoftwareDeliveryKind
{
    BuiltIn = 0,
    NativeBinary = 1,
    WasiModule = 2,
    WebBundle = 3,
    KnowledgeData = 4,
    ToolchainArchive = 5,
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
    IReadOnlyDictionary<string, string>? EnvironmentSecrets = null,
    string? WorkingDirectoryConfigurationKey = null)
{
    public static SoftwareMcp Stdio(
        string command,
        IReadOnlyList<string>? arguments = null,
        IReadOnlyDictionary<string, string>? environmentSecrets = null,
        string? workingDirectoryConfigurationKey = null)
        => new(SoftwareMcpTransport.Stdio, command, arguments ?? [], environmentSecrets, workingDirectoryConfigurationKey);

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
    public SoftwareCategory Category { get; init; } = SoftwareCategory.App;
    public SoftwareDeliveryKind Delivery { get; init; } = SoftwareDeliveryKind.BuiltIn;
    public IReadOnlyList<string> RequiredCapabilities { get; init; } = [];
    public IReadOnlyList<string> ProvidedCapabilities { get; init; } = [];
    public IReadOnlyList<string> Scripts { get; init; } = [];
    public IReadOnlyList<string> Knowledge { get; init; } = [];
    public IReadOnlyList<string> AllowedEgressSniHosts { get; init; } = [];
    public IReadOnlyList<SecretDeclaration> Secrets { get; init; } = [];
    public string? MerkleRootCid { get; init; }
    public string? PublisherEd25519Signature { get; init; }

    [JsonIgnore]
    public Type? SoftwareType { get; init; }

    [JsonIgnore]
    public Action<IServiceCollection, IConfiguration>? ConfigureServicesAction { get; init; }

    [JsonIgnore]
    public IReadOnlyList<Type> NeuronTypes { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<CapabilityId> Provides { get; init; } = [];

    [JsonIgnore]
    public Assembly? ContractsAssembly { get; init; }

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ConfigureServicesAction?.Invoke(services, configuration);
    }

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
        Secrets = Secrets,
        MerkleRootCid = MerkleRootCid,
        PublisherEd25519Signature = PublisherEd25519Signature,
    };
}

[GenerateSerializer, Alias("software.override")]
public sealed record SoftwareOverride(
    [property: Id(0)] SoftwareId Id,
    [property: Id(1)] bool Enabled = true,
    [property: Id(2)] IReadOnlyList<string>? ExtraArguments = null,
    [property: Id(3)] IReadOnlyDictionary<string, string>? SecretBindings = null,
    [property: Id(4)] SoftwareIsolation? IsolationOverride = null,
    [property: Id(5)] IReadOnlyDictionary<string, string>? Settings = null);

public interface ISoftware
{
    static abstract SoftwareDescriptor Descriptor { get; }

    static virtual void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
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

        TSoftware.ConfigureServices(services, configuration);
        descriptor.ConfigureServices(services, configuration);
        return services;
    }
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SoftwarePackageAttribute(string owner, string name, string version) : Attribute
{
    public string Owner { get; } = owner;
    public string Name { get; } = name;
    public string Version { get; } = version;
}

[AttributeUsage(AttributeTargets.Assembly)]
public sealed class ComposeSoftwareCatalogAttribute : Attribute;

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
[JsonSerializable(typeof(IReadOnlyList<SoftwareDescriptor>))]
public partial class SoftwareManifestJsonContext : JsonSerializerContext;

public static class SoftwareManifestCodec
{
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
        var overrideUrl = @override.Settings is not null
            && @override.Settings.TryGetValue("mcp.url", out var configuredUrl)
            && !string.IsNullOrWhiteSpace(configuredUrl)
            ? configuredUrl.Trim()
            : null;
        if (mcp is not null && (overrideUrl is not null || @override.ExtraArguments is { Count: > 0 } || @override.SecretBindings is { Count: > 0 }))
        {
            if (overrideUrl is not null)
            {
                mcp = mcp with { CommandOrEndpoint = overrideUrl };
            }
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
