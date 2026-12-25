using System.Collections.Frozen;

namespace ArtCraft.Suite;

[Flags]
public enum ArtCraftCapabilities
{
    None = 0,
    WasmUi = 1 << 0,
    McpServer = 1 << 1,
    NativeCli = 1 << 2,
    All = WasmUi | McpServer | NativeCli,
}

public sealed record ArtCraftAppDescriptor(
    string Id,
    string Title,
    string Subtitle,
    string Description,
    string Category,
    string AccentHex,
    string Icon,
    int DefaultWebPort,
    int DefaultMcpPort,
    string CliBinary,
    string DefaultDocument,
    string DefaultOutputDocument,
    string DefaultCommandId,
    string DefaultCommandTitle,
    string DefaultParametersJson,
    string[] SupportedExtensions,
    string[] DefaultLayersOrTracks,
    ArtCraftCapabilities Capabilities = ArtCraftCapabilities.All,
    string? WebReleaseVersion = null)
{
    public string IconKey => $"artcraft:{Id}";
    public string McpEndpointUri => $"neuron://local/mcp/{Id}";
    public string DefaultWebUrl => $"http://localhost:{DefaultWebPort}/";
    public string DefaultMcpUrl => $"http://localhost:{DefaultMcpPort}/mcp";
    public string StaticWebPath => $"/artcraft/{Id}/index.html";
    public StudioId Studio => StudioId.TryParse(Id, out var studio) ? studio : throw new InvalidOperationException($"Unregistered studio '{Id}'.");
    public bool HasUpstreamMcp => !string.IsNullOrWhiteSpace(WebReleaseVersion) && Capabilities.HasFlag(ArtCraftCapabilities.McpServer);
    public string OutputFormat
    {
        get
        {
            var ext = Path.GetExtension(DefaultOutputDocument).TrimStart('.').ToLowerInvariant();
            return string.IsNullOrWhiteSpace(ext) ? "png" : ext;
        }
    }
    public string? WebReleaseZipUrl => string.IsNullOrWhiteSpace(WebReleaseVersion)
        ? null
        : $"https://github.com/storytold/{Id}/releases/download/v{WebReleaseVersion}/{Id}-web-{WebReleaseVersion}.zip";
}

public readonly record struct StudioId
{
    public string Value { get; }

    private StudioId(string value) => Value = value;

    public ArtCraftAppDescriptor Descriptor => ArtCraftCatalog.Get(Value);

    public static StudioId Parse(string raw)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raw);
        return ArtCraftCatalog.Get(raw).Studio;
    }

    public static bool TryParse(string? raw, out StudioId studioId)
    {
        if (ArtCraftCatalog.TryGet(raw, out var descriptor))
        {
            studioId = new StudioId(descriptor.Id);
            return true;
        }

        studioId = default;
        return false;
    }

    public override string ToString() => Value ?? string.Empty;
}

public static class ArtCraftCatalog
{
    public const string HubId = "artcraft";

    public static IReadOnlyList<ArtCraftAppDescriptor> All => ArtCraftCatalogEntries.All;

    private static readonly FrozenDictionary<string, ArtCraftAppDescriptor> ByIdMap =
        All.ToFrozenDictionary(static item => item.Id, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyDictionary<string, ArtCraftAppDescriptor> ById => ByIdMap;

    public static bool IsArtCraftApp(string? appId)
        => !string.IsNullOrWhiteSpace(appId) && ByIdMap.ContainsKey(appId.Trim());

    public static bool TryGet(string? appId, out ArtCraftAppDescriptor descriptor)
    {
        if (!string.IsNullOrWhiteSpace(appId) && ByIdMap.TryGetValue(NormalizeAppId(appId), out var found))
        {
            descriptor = found;
            return true;
        }

        descriptor = null!;
        return false;
    }

    public static ArtCraftAppDescriptor Get(string appId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        return TryGet(appId, out var descriptor)
            ? descriptor
            : throw new ArgumentException($"'{appId}' is not an ArtCraft app; supported apps: {string.Join(", ", All.Select(a => a.Id))}.", nameof(appId));
    }

    public static string NormalizeAppId(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "videocraft" => "filmcraft",
        "craft" or "craft-launcher" => "artcraft",
        var trimmed => trimmed,
    };

    public static ArtCraftAppDescriptor? FindByExtension(string? pathOrFileName)
    {
        var ext = string.IsNullOrWhiteSpace(pathOrFileName) ? null : Path.GetExtension(pathOrFileName);
        return string.IsNullOrWhiteSpace(ext)
            ? null
            : All.FirstOrDefault(app => app.SupportedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase));
    }
}
