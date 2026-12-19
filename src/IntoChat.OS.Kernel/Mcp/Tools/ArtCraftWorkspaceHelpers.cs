using DigitalBrain.Capabilities.Storage;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Kernel.Mcp.Tools;

internal sealed partial class ArtCraftTools
{
    private static string NormalizeOptionalFolder(string? rawFolder)
    {
        if (string.IsNullOrWhiteSpace(rawFolder))
        {
            return string.Empty;
        }

        var text = rawFolder.Trim().Replace('\\', '/').Trim('/');
        if (text.Length == 0 || string.Equals(text, "work", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        if (text.StartsWith("work/", StringComparison.OrdinalIgnoreCase))
        {
            text = text["work/".Length..].Trim('/');
            return text.Length == 0 ? string.Empty : SafeRelativePath.Parse(text).Value;
        }

        var first = text.Split('/', 2)[0];
        if (first is "local" or "drive" or "workspaces")
        {
            throw new ArgumentException($"'/{first}' is not a valid workspace folder path.", nameof(rawFolder));
        }

        return SafeRelativePath.Parse(text).Value;
    }

    private static async Task<Item?> WalkAsync(IStorage storage, string relative, CancellationToken ct)
    {
        var roots = await storage.Roots(ct).ConfigureAwait(false);
        if (roots.Count == 0)
        {
            return null;
        }

        var current = roots[0];
        foreach (var segment in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Kind != ItemKind.Folder || await FindChildAsync(storage, current.Id, segment, ct).ConfigureAwait(false) is not { } next)
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    private static async Task<Item?> FindChildAsync(IStorage storage, ItemId folder, string name, CancellationToken ct)
    {
        try
        {
            var all = await ListAllChildrenAsync(storage, folder, ct).ConfigureAwait(false);
            return all.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        catch (NotFound)
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<Item>> ListAllChildrenAsync(IStorage storage, ItemId folder, CancellationToken ct)
    {
        var items = new List<Item>();
        string? cursor = null;
        do
        {
            var page = await storage.List(folder, new ListQuery(Cursor: cursor, PageSize: 200), ct).ConfigureAwait(false);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null && items.Count < 10_000);
        return items;
    }
}
