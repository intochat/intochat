using System.Text.Json;
using System.Text.Json.Serialization;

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

public interface ISoftwareContext
{
    BrainId BrainId { get; }

    IBrain Brain { get; }

    Microsoft.Extensions.DependencyInjection.IServiceCollection Services { get; }

    ISoftwareContext Neuron(Func<BrainId, INeuron> factory);

    ISoftwareContext Synapse(ISynapse synapse);

    ISoftwareContext Behavior(Func<IBrain, CancellationToken, Task> behavior);

    ISoftwareContext ProvideCapability<TCapability, [System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>()
        where TCapability : class
        where TImplementation : class, TCapability;

    ISoftwareContext ProvideCapability<TCapability>(TCapability instance)
        where TCapability : class;
}

public interface ISoftwareStateProvider
{
    string ProviderId { get; }

    ValueTask<byte[]?> ReadAsync(SoftwareId owner, string key, CancellationToken ct = default);

    ValueTask WriteAsync(SoftwareId owner, string key, ReadOnlyMemory<byte> payload, CancellationToken ct = default);

    ValueTask<bool> DeleteAsync(SoftwareId owner, string key, CancellationToken ct = default);

    ValueTask<IReadOnlyList<string>> ListKeysAsync(SoftwareId owner, string? prefix = null, CancellationToken ct = default);
}

public interface ISoftware
{
    static abstract SoftwareDescriptor Descriptor { get; }

    static virtual SoftwareDescriptor Manifest => TFallbackDescriptor();

    static virtual void Mount(ISoftwareContext context)
    {
    }

    private static SoftwareDescriptor TFallbackDescriptor()
        => throw new NotSupportedException("Access TSoftware.Descriptor statically.");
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
