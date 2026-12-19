using System.Text.Json;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Workspace;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class ToolPolicy
{
    public static string[] SourcesFor(AppManifest app, IReadOnlyDictionary<string, string>? boundSlots)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Agent is null)
        {
            return [];
        }

        var sources = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        AddBoundSlotSources(app, boundSlots, sources, seen);
        AddExplicitToolSources(app.Agent.ToolSources, sources, seen);
        return [.. sources];
    }

    public static string NormalizeAppId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var value = raw.Trim();
        if (Host.Primitives.AppRef.TryParse(value, out var appRef))
        {
            value = appRef.Name;
        }
        else if (value.StartsWith("apps/", StringComparison.OrdinalIgnoreCase))
        {
            value = value["apps/".Length..];
        }

        if (value.StartsWith("app.", StringComparison.OrdinalIgnoreCase))
        {
            value = value["app.".Length..];
        }

        return value.Trim();
    }

    public static IReadOnlyList<string> OpenAppsFromWorkspace(WorkspaceState? workspace)
    {
        if (workspace is null)
        {
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var view in workspace.OpenViews ?? [])
        {
            AddApp(result, seen, view?.App);
        }

        foreach (var tab in (workspace.Windows ?? []).Where(static w => w?.Tabs is not null).SelectMany(static w => w!.Tabs!))
        {
            AddApp(result, seen, tab?.App);
        }

        foreach (var open in workspace.Open ?? [])
        {
            AddApp(result, seen, open);
        }

        return result;
    }

    public static IReadOnlyList<string> AppsForAssistant(
        IReadOnlyList<string>? alwaysOn,
        IReadOnlyList<string>? openApps,
        IReadOnlyList<string>? openedByConversation)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AppendApps(result, seen, alwaysOn);
        AppendApps(result, seen, openApps);
        AppendApps(result, seen, openedByConversation);
        return result;
    }

    public static string? TryExtractLaunchedAppId(string toolName, IDictionary<string, object?>? arguments)
    {
        if (string.IsNullOrWhiteSpace(toolName)
            || !toolName.EndsWith("_launch", StringComparison.OrdinalIgnoreCase)
            || arguments is not { Count: > 0 })
        {
            return null;
        }

        foreach (var key in new[] { "appId", "app" })
        {
            if (ExtractNormalizedApp(arguments, key) is { Length: > 0 } normalized)
            {
                return normalized;
            }
        }

        return null;
    }

    private static void AddBoundSlotSources(AppManifest app, IReadOnlyDictionary<string, string>? boundSlots, List<string> sources, HashSet<string> seen)
    {
        if (boundSlots is not { Count: > 0 })
        {
            return;
        }

        foreach (var slot in app.Slots ?? [])
        {
            if (slot is null || string.IsNullOrWhiteSpace(slot.Name) || !boundSlots.TryGetValue(slot.Name, out var canonicalKey) || string.IsNullOrWhiteSpace(canonicalKey))
            {
                continue;
            }

            var key = AppAgentToolSourcePolicy.ValidateKeyFormat(canonicalKey).Key;
            if (seen.Add(key))
            {
                sources.Add(key);
            }
        }
    }

    private static void AddExplicitToolSources(string[]? toolSources, List<string> sources, HashSet<string> seen)
    {
        foreach (var source in toolSources ?? [])
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                continue;
            }

            var key = AppAgentToolSourcePolicy.ValidateKeyFormat(source).Key;
            if (seen.Add(key))
            {
                sources.Add(key);
            }
        }
    }

    private static void AddApp(List<string> target, HashSet<string> seenSet, string? candidate)
    {
        var normalized = NormalizeAppId(candidate);
        if (normalized.Length > 0 && seenSet.Add(normalized))
        {
            target.Add(normalized);
        }
    }

    private static void AppendApps(List<string> target, HashSet<string> seenSet, IReadOnlyList<string>? items)
    {
        if (items is null)
        {
            return;
        }

        foreach (var raw in items)
        {
            AddApp(target, seenSet, raw);
        }
    }

    private static string? ExtractNormalizedApp(IDictionary<string, object?> arguments, string key)
    {
        foreach (var entry in arguments)
        {
            if (!string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase) || entry.Value is null)
            {
                continue;
            }

            var raw = entry.Value switch
            {
                string text => text,
                JsonElement { ValueKind: JsonValueKind.String } el => el.GetString(),
                _ => null,
            };

            var normalized = NormalizeAppId(raw);
            if (normalized.Length > 0)
            {
                return normalized;
            }
        }

        return null;
    }
}
