using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Sdk.Storage;

namespace IntoChat.Sdk.Sandbox.Packages;

[GenerateSerializer, Alias("apps.slot-spec")]
public sealed record AppSlotSpec(
    [property: Id(0)] string Name,
    [property: Id(1)] string Contract,
    [property: Id(2)] bool Required = true,
    [property: Id(3)] string Description = "",
    [property: Id(4)] FolderAccess Access = FolderAccess.Read,
    [property: Id(5)] string DefaultPath = "");

[GenerateSerializer, Alias("apps.command-spec")]
public sealed record AppCommandSpec(
    [property: Id(0)] string Name,
    [property: Id(1)] string Description = "");

[GenerateSerializer, Alias("apps.package-needs")]
public sealed record AppPackageNeeds(
    [property: Id(0)] AppSlotSpec[] Slots,
    [property: Id(1)] string[] Signals,
    [property: Id(2)] string[] Schedules,
    [property: Id(3)] AppCommandSpec[] Commands)
{
    public static AppPackageNeeds Empty { get; } = new([], [], [], []);
}

[GenerateSerializer, Alias("apps.package-source-file")]
public sealed record AppSourceFile(
    [property: Id(0)] string Path,
    [property: Id(1)] string Code);

[GenerateSerializer, Alias("apps.package")]
public sealed record AppPackage(
    [property: Id(0)] string Key,
    [property: Id(1)] string Version,
    [property: Id(2)] string Title,
    [property: Id(3)] string Summary,
    [property: Id(4)] string Icon,
    [property: Id(5)] string Category,
    [property: Id(6)] string Author,
    [property: Id(7)] AppSourceFile[] SourceFiles,
    [property: Id(8)] AppPackageNeeds Needs,
    [property: Id(9)] string DefaultSettingsJson,
    [property: Id(10)] string Digest)
{
    public static string ComputeDigest(string key, string version, IReadOnlyList<AppSourceFile> sources, string defaultSettingsJson = "{}")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(sources);

        var sb = new StringBuilder(256);
        sb.Append(key).Append('|').Append(version).Append('|').Append(defaultSettingsJson);
        foreach (var file in sources.OrderBy(file => file.Path, StringComparer.Ordinal))
        {
            sb.Append('|').Append(file.Path).Append(':').Append(file.Code);
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexStringLower(hash);
    }
}

[GenerateSerializer, Alias("apps.folder-binding")]
public sealed record FolderSlotBinding(
    [property: Id(0)] string Slot,
    [property: Id(1)] string HostPath,
    [property: Id(2)] FolderAccess Access = FolderAccess.Read,
    [property: Id(3)] bool AutoSuggested = false);

[GenerateSerializer, Alias("apps.missing-connector-proposal")]
public sealed record MissingConnectorProposal(
    [property: Id(0)] string ConnectorId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Reason,
    [property: Id(3)] string SlotName,
    [property: Id(4)] bool CanAutoConnectLocal);
