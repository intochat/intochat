using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.Files.Contracts;
using IntoChat.Telemetry;

namespace IntoChat.Software.Files.Internal;

internal sealed record FilesMountDto(string Label, string SourceKind, string Uri);
internal sealed record FilesMountListResult(FilesMountDto[] Mounts);
internal sealed record FilesSearchItemDto(string Name, string Uri, string Source, long SizeBytes, string AppId);
internal sealed record FilesSearchResult(FilesSearchItemDto[] Files);
internal sealed record FilesOpenToolResult(bool Ok, string? AppId, string? Uri, string? Error, int? LeasedRootsCount);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FilesMountListResult))]
[JsonSerializable(typeof(FilesSearchResult))]
[JsonSerializable(typeof(FilesOpenToolResult))]
internal sealed partial class FilesToolsJsonContext : JsonSerializerContext;

internal sealed class FilesToolContributor(
    IStorageMounts? storageMounts = null,
    INeuronProxies? proxies = null,
    IGrainSignalSink? signalSink = null,
    ILocalFolderLeaseBroker? leaseBroker = null) : ISoftwareToolContributor
{
    public const string ListMountsTool = "files_list_mounts";
    public const string SearchTool = "files_search";
    public const string OpenInStudioTool = "files_open_in_studio";

    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor(
            Name: ListMountsTool,
            Description: "List all mounted storage sources (Local PC leased folders, IntoChat Workspace, Google Drive, IntoChat Cloud, Mesh).",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{}}"""),
        new SoftwareToolDescriptor(
            Name: SearchTool,
            Description: "Search files across mounted storage sources by name and return lightweight metadata and storage:// URIs (never raw file bytes).",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"query":{"type":"string","description":"Filename or keyword to search for."},"mount":{"type":"string","description":"Optional mount filter: all, local, workspace, gdrive, cloud, mesh."}},"required":["query"]}"""),
        new SoftwareToolDescriptor(
            Name: OpenInStudioTool,
            Description: "Open a file (local leased path or storage:// URI) in its associated IntoChat or ArtCraft studio window.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"uri":{"type":"string","description":"Full local leased path or storage://<mount>/<path> URI to open."},"appId":{"type":"string","description":"Optional target app or studio ID override (e.g. figcraft, gridcraft, notes)."}},"required":["uri"]}"""),
    ];

    public async Task<string> InvokeAsync(
        BrainId brain,
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default)
    {
        if (string.Equals(toolName, ListMountsTool, StringComparison.OrdinalIgnoreCase))
        {
            return await ListMountsAsync(brain, ct);
        }

        if (string.Equals(toolName, SearchTool, StringComparison.OrdinalIgnoreCase))
        {
            return await SearchFilesAsync(brain, arguments, ct);
        }

        if (string.Equals(toolName, OpenInStudioTool, StringComparison.OrdinalIgnoreCase))
        {
            return await OpenInStudioAsync(brain, arguments, ct);
        }

        throw new ArgumentException($"Unknown Files tool '{toolName}'.", nameof(toolName));
    }

    private async Task<string> ListMountsAsync(BrainId brain, CancellationToken ct)
    {
        var list = storageMounts is not null
            ? await storageMounts.ListAsync(brain, ct)
            : [];
        var dto = new FilesMountListResult(
            list.Select(static m => new FilesMountDto(m.Label, m.SourceKind.ToString(), $"storage://{m.Label}/")).ToArray());
        return JsonSerializer.Serialize(dto, FilesToolsJsonContext.Default.FilesMountListResult);
    }

    private async Task<string> SearchFilesAsync(BrainId brain, JsonElement arguments, CancellationToken ct)
    {
        var query = arguments.TryGetProperty("query", out var q) ? q.GetString()?.Trim() ?? string.Empty : string.Empty;
        var mount = arguments.TryGetProperty("mount", out var m) ? m.GetString()?.Trim() ?? "all" : "all";
        IntoChatTelemetry.FilesSearches.Add(1);

        ILocalDiskStorage? localDisk = proxies?.Get<ILocalDiskStorage>(new NeuronId(brain, ILocalDiskStorage.TypeName, ILocalDiskStorage.DefaultKey));
        var (entries, _) = await FilesCatalogBuilder.HydrateAsync(brain, storageMounts, localDisk, ct);
        var matches = FilesCatalogBuilder.FilterEntries(entries, mount, "all", "all", query);

        var dto = new FilesSearchResult(
            matches.Select(static f => new FilesSearchItemDto(f.Name, f.FullDisplayPath, f.SourceBadge, f.SizeBytes, f.AppId)).ToArray());
        return JsonSerializer.Serialize(dto, FilesToolsJsonContext.Default.FilesSearchResult);
    }

    private async Task<string> OpenInStudioAsync(BrainId brain, JsonElement arguments, CancellationToken ct)
    {
        var uri = arguments.TryGetProperty("uri", out var u) ? u.GetString()?.Trim() : null;
        if (string.IsNullOrWhiteSpace(uri))
        {
            return JsonSerializer.Serialize(
                new FilesOpenToolResult(false, null, null, "Parameter 'uri' is required.", null),
                FilesToolsJsonContext.Default.FilesOpenToolResult);
        }

        var appOverride = arguments.TryGetProperty("appId", out var a) ? a.GetString()?.Trim() : null;
        var assoc = FileAssociationCatalog.Resolve(uri);
        var appId = !string.IsNullOrWhiteSpace(appOverride) ? appOverride : assoc.AppId;

        if (!uri.StartsWith("storage://", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(uri) && leaseBroker is not null)
        {
            try
            {
                _ = await leaseBroker.AuthorizePathAsync(brain, null, uri, writeAccess: false, ct);
            }
            catch (ConfinementDenied)
            {
                var roots = await leaseBroker.ListRootsAsync(brain, ct);
                return JsonSerializer.Serialize(
                    new FilesOpenToolResult(false, appId, uri, "lease_required", roots.Length),
                    FilesToolsJsonContext.Default.FilesOpenToolResult);
            }
        }

        IntoChatTelemetry.FilesOpens.Add(1, new KeyValuePair<string, object?>("app_id", appId));
        if (signalSink is not null)
        {
            await signalSink.PublishAsync(
                new NeuronId(brain, IFilesExplorer.TypeName, "default"),
                new WindowOpenRequested(appId, uri, PopOut: true),
                ephemeral: true,
                CancellationToken.None);
        }

        return JsonSerializer.Serialize(
            new FilesOpenToolResult(true, appId, uri, null, null),
            FilesToolsJsonContext.Default.FilesOpenToolResult);
    }
}
