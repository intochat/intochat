using System.Collections.Frozen;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.CreativeStudio;

/// <summary>On-demand availability state for a studio's Rust WASM web bundle.</summary>
public enum WasmBundleStatus
{
    Builtin = 0,
    OnDemand = 1,
    Cached = 2,
}

/// <summary>Projection of an <see cref="ArtCraftAppDescriptor"/> exposed without leaking Plugins.Contracts namespaces into Screens.</summary>
public sealed record CreativeStudioDescriptor(
    string Id,
    string Title,
    string Subtitle,
    string Description,
    string Category,
    string AccentHex,
    string Icon,
    string DefaultDocument,
    string DefaultOutputDocument,
    string DefaultCommandId,
    string DefaultCommandTitle,
    string DefaultParametersJson,
    string[] SupportedExtensions,
    string[] DefaultLayersOrTracks,
    string StaticWebPath,
    string? WebReleaseVersion,
    string? WebReleaseZipUrl)
{
    public string McpEndpointUri => $"neuron://local/mcp/{Id}";

    public bool SupportsWasmUi => true;

    public WasmBundleStatus GetBundleStatus(string? cacheRoot = null)
        => ArtCraftWasmBundleManager.GetBundleStatus(Id, cacheRoot);

    internal static CreativeStudioDescriptor From(ArtCraftAppDescriptor d) => new(
        d.Id,
        d.Title,
        d.Subtitle,
        d.Description,
        d.Category,
        d.AccentHex,
        d.Icon,
        d.DefaultDocument,
        d.DefaultOutputDocument,
        d.DefaultCommandId,
        d.DefaultCommandTitle,
        d.DefaultParametersJson,
        d.SupportedExtensions,
        d.DefaultLayersOrTracks,
        d.StaticWebPath,
        d.WebReleaseVersion,
        d.WebReleaseZipUrl);
}

/// <summary>Catalog wrapper multiplexing all 17 ArtCraft studios for <c>CreativeStudioApp</c>.</summary>
public static class CreativeStudioCatalog
{
    public const string HubStudioId = ArtCraftCatalog.HubId;

    public static IReadOnlyList<CreativeStudioDescriptor> All { get; } =
        [.. ArtCraftCatalog.All.Select(CreativeStudioDescriptor.From)];

    private static readonly FrozenDictionary<string, CreativeStudioDescriptor> ByIdMap =
        All.ToFrozenDictionary(static item => item.Id, StringComparer.OrdinalIgnoreCase);

    public static string NormalizeStudioId(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? HubStudioId : ArtCraftCatalog.NormalizeAppId(raw);

    public static bool TryGet(string? studioId, out CreativeStudioDescriptor descriptor)
    {
        if (!string.IsNullOrWhiteSpace(studioId) && ByIdMap.TryGetValue(NormalizeStudioId(studioId), out var found))
        {
            descriptor = found;
            return true;
        }

        descriptor = null!;
        return false;
    }

    public static CreativeStudioDescriptor Get(string studioId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studioId);
        return TryGet(studioId, out var descriptor)
            ? descriptor
            : throw new ArgumentException($"'{studioId}' is not a Creative Studio profile; supported studios: {string.Join(", ", All.Select(static a => a.Id))}.", nameof(studioId));
    }

    public static CreativeStudioDescriptor? FindByExtension(string? pathOrFileName)
        => ArtCraftCatalog.FindByExtension(pathOrFileName) is { } match ? FromMatch(match) : null;

    private static CreativeStudioDescriptor FromMatch(ArtCraftAppDescriptor match)
        => ByIdMap.TryGetValue(match.Id, out var found) ? found : CreativeStudioDescriptor.From(match);
}
