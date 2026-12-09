using DigitalBrain;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.ArtCraft;

/// <summary>
/// Anti-corruption layer translating Brain-scoped workspace document paths (<c>/work/portrait.png</c> or <c>reports/deck.pptx</c>)
/// to physical container mount paths (<c>{mountRoot}/brains/{brainId}/workspace/{relative}</c>) inside the unified ArtCraft MCP suite container.
/// Enforces strict per-Brain confinement via <see cref="SafeRelativePath"/> so no Brain can construct a path outside its own workspace root.
/// </summary>
public static class ArtCraftWorkspaceMount
{
    public const string DefaultMountRoot = "/workspaces";
    private const string LegacyMount = "work";

    public static string NormalizeRelativePath(string? rawPath)
    {
        if (rawPath is null) { throw new ArgumentNullException(nameof(rawPath)); }
        if (rawPath.Contains('\0', StringComparison.Ordinal)) { throw new ArgumentException("The path is not valid.", nameof(rawPath)); }

        var text = rawPath.Trim().Replace('\\', '/');
        if (text.StartsWith("neuron://", StringComparison.OrdinalIgnoreCase))
        {
            var schemeSplit = text.IndexOf('/', "neuron://".Length);
            text = schemeSplit >= 0 ? text[schemeSplit..] : string.Empty;
        }

        if (text.StartsWith('/'))
        {
            text = text.TrimStart('/');
            var first = text.Split('/', 2)[0];
            if (string.Equals(first, LegacyMount, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Length > first.Length ? text[(first.Length + 1)..] : string.Empty;
            }
            else if (first is "local" or "drive" or "workspaces")
            {
                throw new ArgumentException($"'/{first}' is not a valid workspace document path.", nameof(rawPath));
            }
        }

        text = text.Trim('/');
        if (text.Length == 0)
        {
            throw new ArgumentException("The path names no file.", nameof(rawPath));
        }

        return SafeRelativePath.Parse(text).Value;
    }

    public static string ToStoredPath(string rawPath)
        => "/" + LegacyMount + "/" + NormalizeRelativePath(rawPath);

    public static string ToContainerPath(BrainId brain, string rawPath, string? mountRoot = null)
    {
        var brainSegment = ValidateBrainSegment(brain);
        var relative = NormalizeRelativePath(rawPath);
        var root = string.IsNullOrWhiteSpace(mountRoot) ? DefaultMountRoot : mountRoot.Trim().Replace('\\', '/').TrimEnd('/');
        return $"{root}/brains/{brainSegment}/workspace/{relative}";
    }

    private static string ValidateBrainSegment(BrainId brain)
    {
        var value = brain.Value;
        if (string.IsNullOrWhiteSpace(value)
            || value.Contains(':', StringComparison.Ordinal)
            || !SafeRelativePath.TryParse(value, out var safe)
            || safe.Value.Contains('/', StringComparison.Ordinal)
            || !string.Equals(safe.Value, value, StringComparison.Ordinal))
        {
            throw new ArgumentException("The brain identifier is not a valid confined folder segment.", nameof(brain));
        }

        return value;
    }
}
