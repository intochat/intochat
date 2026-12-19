using System.Text;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using IntoChat.Sdk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

internal static partial class AppPackageExtensions
{
    public const string PackageManifestFile = "package.json";

    public static AppBundle ToAppBundle(this AppPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [PackageManifestFile] = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(package, typeof(AppPackage))),
        };
        foreach (var file in package.SourceFiles) { files[file.Path] = file.Code; }
        var ops = package.Needs.Commands.Select(cmd => new AppOperation(cmd.Name, string.IsNullOrWhiteSpace(cmd.Description) ? cmd.Name : cmd.Description)).ToArray();
        return new AppBundle(package.Key, package.Version, new AppManifest(package.Title, package.Summary, ops, [], [], Icon: package.Icon), package.Summary, files);
    }

    public static MarketplaceListing ToMarketplaceListing(this AppPackage package, AppSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        var publisher = string.IsNullOrWhiteSpace(package.Author) ? ShippedApps.Publisher : package.Author;
        return new MarketplaceListing(publisher, source ?? new AppSource.Shipped(), package.Key, package.Title, package.Summary, package.Version, package.Icon, Package: package);
    }

    public static AppPackage? TryFromFiles(
        string appKey, string version, IReadOnlyDictionary<string, string>? files,
        string? fallbackTitle = null, string? fallbackSummary = null, string? fallbackAuthor = null, ILogger? logger = null)
    {
        if (files is null || files.Count == 0) { return null; }
        if (files.TryGetValue(PackageManifestFile, out var json) && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                if (RuntimeProtocol.Deserialize(Encoding.UTF8.GetBytes(json), typeof(AppPackage)) is AppPackage parsed) { return parsed; }
            }
            catch (JsonException error) { WarnMalformedManifest(logger ?? NullLogger.Instance, error); }
        }
        var csFiles = files.Where(kv => kv.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new AppSourceFile(kv.Key, kv.Value)).ToArray();
        if (csFiles.Length == 0) { return null; }
        var cleanVer = string.IsNullOrWhiteSpace(version) ? "1.0.0" : version;
        return new AppPackage(appKey, cleanVer, string.IsNullOrWhiteSpace(fallbackTitle) ? appKey : fallbackTitle,
            fallbackSummary ?? "", "apps", "Automation", fallbackAuthor ?? "", csFiles, AppPackageNeeds.Empty, "{}", AppPackage.ComputeDigest(appKey, cleanVer, csFiles));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Malformed package manifest JSON; synthesizing AppPackage from source files.")]
    private static partial void WarnMalformedManifest(ILogger logger, Exception exception);
}

internal sealed class NullSandboxRuntimeBridge : ISandboxRuntimeBridge
{
    public Task<SandboxDeploymentResult> DeployPackageAsync(string brainId, AppPackage package, string? settingsJson, string? stateJson, CancellationToken cancellationToken = default)
        => DeployPackageAsync(brainId, package, [], stateJson, settingsJson, cancellationToken);

    public Task<SandboxDeploymentResult> DeployPackageAsync(
        string brainId, AppPackage package, byte[] assemblyBytes, string? stateJson, string? settingsJson, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new SandboxDeploymentResult(true, null, package.Needs.Signals, package.Needs.Schedules,
            [.. package.Needs.Commands.Select(c => c.Name)], new View(package.Title, new Column([new Text(package.Summary)]))));
    }

    public Task<SandboxDispatchResult> DispatchSignalAsync(string brainId, string appKey, string signalName, string payloadJson, CancellationToken cancellationToken = default)
        => Task.FromResult(new SandboxDispatchResult(false, null, null, null, "External sandbox URL is not configured."));

    public Task<SandboxDispatchResult> DispatchCommandAsync(string brainId, string appKey, string command, string? payloadJson = null, CancellationToken cancellationToken = default)
        => Task.FromResult(new SandboxDispatchResult(false, null, null, null, "External sandbox URL is not configured."));

    public Task ForwardSignalAsync(string brainId, string signalName, string payloadJson, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
