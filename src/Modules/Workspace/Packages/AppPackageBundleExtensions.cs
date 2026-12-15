using System.Reflection;
using System.Text.Json;
using IntoChat.Sdk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Helpers converting between portable <see cref="AppPackage"/> definitions, <see cref="AppBundle"/> files,
/// and <see cref="MarketplaceListing"/> metadata, plus an in-process <see cref="ISandboxRuntimeBridge"/> fallback.
/// </summary>
internal static partial class AppPackageExtensions
{
    public const string PackageManifestFile = "package.json";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public static AppBundle ToAppBundle(this AppPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [PackageManifestFile] = System.Text.Encoding.UTF8.GetString(DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(package, typeof(AppPackage))),
        };

        foreach (var file in package.SourceFiles)
        {
            files[file.Path] = file.Code;
        }

        var operations = package.Needs.Commands
            .Select(cmd => new AppOperation(cmd.Name, string.IsNullOrWhiteSpace(cmd.Description) ? cmd.Name : cmd.Description))
            .ToArray();

        var manifest = new AppManifest(
            package.Title,
            package.Summary,
            operations,
            [],
            [],
            Icon: package.Icon);
        return new AppBundle(package.Key, package.Version, manifest, package.Summary, files);
    }

    public static MarketplaceListing ToMarketplaceListing(this AppPackage package, AppSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        var publisher = string.IsNullOrWhiteSpace(package.Author) ? ShippedApps.Publisher : package.Author;
        return new MarketplaceListing(
            publisher,
            source ?? new AppSource.Shipped(),
            package.Key,
            package.Title,
            package.Summary,
            package.Version,
            package.Icon,
            Package: package);
    }

    public static AppPackage? TryFromFiles(string appKey, string version, IReadOnlyDictionary<string, string>? files, string? fallbackTitle = null, string? fallbackSummary = null, string? fallbackAuthor = null, ILogger? logger = null)
    {
        if (files is null || files.Count == 0)
        {
            return null;
        }

        if (files.TryGetValue(PackageManifestFile, out var json) && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                if (DigitalBrain.Invocation.RuntimeProtocol.Deserialize(System.Text.Encoding.UTF8.GetBytes(json), typeof(AppPackage)) is AppPackage parsed)
                {
                    return parsed;
                }
            }
            catch (JsonException error)
            {
                var log = logger ?? NullLogger.Instance;
                Warn_Malformed_package_manifest_JSON_synt(log, error);
            }
        }

        var csFiles = files
            .Where(kv => kv.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new AppSourceFile(kv.Key, kv.Value))
            .ToArray();

        if (csFiles.Length == 0)
        {
            return null;
        }

        return new AppPackage(
            appKey,
            string.IsNullOrWhiteSpace(version) ? "1.0.0" : version,
            string.IsNullOrWhiteSpace(fallbackTitle) ? appKey : fallbackTitle,
            fallbackSummary ?? "",
            "apps",
            "Automation",
            fallbackAuthor ?? "",
            csFiles,
            AppPackageNeeds.Empty,
            "{}",
            AppPackage.ComputeDigest(appKey, string.IsNullOrWhiteSpace(version) ? "1.0.0" : version, csFiles));
    }
}

/// <summary>
/// Default fallback <see cref="ISandboxRuntimeBridge"/> used in unit tests and headless silos when no external
/// container URL is configured. Reports a synthetic view without executing untrusted dynamic assemblies on host.
/// </summary>
internal sealed partial class NullSandboxRuntimeBridge : ISandboxRuntimeBridge
{
    public Task<SandboxDeploymentResult> DeployPackageAsync(
        string brainId,
        AppPackage package,
        string? settingsJson,
        string? stateJson,
        CancellationToken cancellationToken = default)
        => DeployPackageAsync(brainId, package, [], stateJson, settingsJson, cancellationToken);

    public Task<SandboxDeploymentResult> DeployPackageAsync(
        string brainId,
        AppPackage package,
        byte[] assemblyBytes,
        string? stateJson,
        string? settingsJson,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = assemblyBytes;
        _ = stateJson;
        _ = settingsJson;
        return Task.FromResult(new SandboxDeploymentResult(
            Succeeded: true,
            Error: null,
            package.Needs.Signals,
            package.Needs.Schedules,
            [.. package.Needs.Commands.Select(c => c.Name)],
            new DigitalBrain.UI.View(package.Title, new DigitalBrain.UI.Column([new DigitalBrain.UI.Text(package.Summary)]))));
    }

    public Task<SandboxDispatchResult> DispatchSignalAsync(string brainId, string appKey, string signalName, string payloadJson, CancellationToken cancellationToken = default)
        => Task.FromResult(new SandboxDispatchResult(Handled: false, null, null, null, "External sandbox URL is not configured."));

    public Task<SandboxDispatchResult> DispatchCommandAsync(string brainId, string appKey, string command, string? payloadJson = null, CancellationToken cancellationToken = default)
        => Task.FromResult(new SandboxDispatchResult(Handled: false, null, null, null, "External sandbox URL is not configured."));

    public Task ForwardSignalAsync(string brainId, string signalName, string payloadJson, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Malformed package manifest JSON; synthesizing AppPackage from source files.")]
    private static partial void Warn_Malformed_package_manifest_JSON_synt(ILogger logger, Exception exception);
}
