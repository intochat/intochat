using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using System.Text;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal static partial class AppPackageExtensions
{
    public const string PackageManifestFile = "package.json";

    public static SoftwareAppPackage ToAppBundle(this AppPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [PackageManifestFile] = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(package, typeof(AppPackage))),
        };
        foreach (var file in package.SourceFiles) { files[file.Path] = file.Code; }
        var ops = package.Needs.Commands.Select(cmd => new AppOperation(cmd.Name, string.IsNullOrWhiteSpace(cmd.Description) ? cmd.Name : cmd.Description)).ToArray();
        return new SoftwareAppPackage(package.Key, package.Version, new SoftwareScreenSpec(package.Title, package.Summary, ops, [], [], Icon: package.Icon), package.Summary, files);
    }

    public static MarketplaceListing ToMarketplaceListing(this AppPackage package, AppSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        var publisher = string.IsNullOrWhiteSpace(package.Author) ? BuiltInSoftware.Publisher : package.Author;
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
