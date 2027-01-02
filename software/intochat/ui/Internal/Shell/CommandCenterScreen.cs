using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.UI.Internal.Shell;

[Signal("console.open")]
public sealed partial record CommandCenterOpen : Signal;

[Signal("console.search")]
public sealed partial record CommandCenterSearch(string Value = "") : Signal;

[Signal("console.toggle-dark")]
public sealed partial record CommandCenterToggleDark : Signal;

[GenerateSerializer, Alias("ui.command-center.state")]
public sealed partial record CommandCenterState(
    [property: Id(0)] string Query = "",
    [property: Id(1)] bool DarkMode = true,
    [property: Id(2)] string LastAction = "",
    [property: Id(3)] string[]? RecentQueries = null)
{
    public CommandCenterState() : this("", true, "", []) { }
}

internal sealed record CommandCatalogEntry(
    string Key,
    string Title,
    string Subtitle,
    string BrandAsset,
    string TrailingBadge,
    Intent Intent,
    string Keywords);

[GrainType("app.console")]
[Screen("app.console", Title = "Command Center", Icon = "terminal", Category = "System", Dock = 1)]
internal sealed partial class CommandCenterScreen : Screen<CommandCenterState>
{
    private const string PreviewSubtitle = "Preview";

    private readonly IAppVisibility? _visibility;
    private CommandCatalogEntry[] _entries = [];

    [ActivatorUtilitiesConstructor]
    public CommandCenterScreen(
        [PersistentState("command-center", "brain-state")] IPersistentState<CommandCenterState> state,
        IAppVisibility? visibility = null)
        : base(state)
    {
        _visibility = visibility;
    }

    internal CommandCenterScreen(IAppVisibility? visibility = null)
        : this(new InMemoryPersistentState<CommandCenterState>(), visibility)
    {
    }

    internal IReadOnlyList<CommandCatalogEntry> Entries => _entries;

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<CommandCenterScreen>(
        "console",
        "1.0.0",
        description: "Command Center (Ctrl + /) launcher, settings search, and Ask Assistant dispatch.",
        operations:
        [
            new("open", "Open Command Center."),
            new("search", "Search apps, files, settings, or ask Assistant."),
        ]);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await HydrateEntriesAsync(cancellationToken);
        await ShowEphemeral(State);
    }

    [On]
    public async Task Open(CommandCenterOpen _)
    {
        await HydrateEntriesAsync(CancellationToken.None);
        await ShowEphemeral(State);
    }

    [On]
    public Task OnSearch(CommandCenterSearch msg)
    {
        ArgumentNullException.ThrowIfNull(msg);
        var query = msg.Value ?? string.Empty;
        IntoChatTelemetry.UiCommandCenterQueries.Add(1);

        var recent = State.RecentQueries ?? [];
        var trimmed = query.Trim();
        if (trimmed.Length > 0)
        {
            recent =
            [
                trimmed,
                .. recent.Where(q => !string.Equals(q, trimmed, StringComparison.OrdinalIgnoreCase)).Take(9),
            ];
        }

        return ShowEphemeral(State with { Query = query, RecentQueries = recent });
    }

    [On]
    public Task OnToggleDark(CommandCenterToggleDark _)
    {
        var nextDark = !State.DarkMode;
        return Show(State with { DarkMode = nextDark, LastAction = nextDark ? "dark-mode:on" : "dark-mode:off" });
    }

    private static string CommandCenterShortcut => OperatingSystem.IsMacOS() ? "⌥Space" : "Ctrl + /";
    private static string NewChatShortcut => OperatingSystem.IsMacOS() ? "⌘N" : "Ctrl+N";
    private static string SettingsShortcut => OperatingSystem.IsMacOS() ? "⌘," : "Ctrl+,";

    protected override View Render(CommandCenterState s)
    {
        var entries = _entries.Length > 0 ? _entries : BuildEntries(ReadRegisteredTiles());
        var trimmed = (s.Query ?? string.Empty).Trim();
        var items = BuildRows(s, entries, trimmed);

        return new View(
            $"Command Center ({CommandCenterShortcut})",
            new CommandPalette(
                Key: "palette:command-center",
                Title: "Command Center",
                Query: s.Query ?? string.Empty,
                Items: items,
                Placeholder: "Search apps, settings, or ask Assistant...",
                ShortcutHint: CommandCenterShortcut,
                BrandAsset: BrandAssets.App("command_center"),
                OnQueryChanged: Sends(new CommandCenterSearch()),
                AutoFocus: true,
                TabIndex: 0));
    }

    private async Task HydrateEntriesAsync(CancellationToken ct)
        => _entries = BuildEntries(await ReadInstalledTilesAsync(ct) is { Length: > 0 } installed ? installed : ReadRegisteredTiles());

    private async Task<AppTile[]> ReadInstalledTilesAsync(CancellationToken ct)
    {
        if (!IsAttached) { return []; }
        try
        {
            return await ResolveContract<IInstalledApps>(new NeuronId(Id.Brain, "apps.installed", IInstalledApps.DefaultKey)).List().WaitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    private AppTile[] ReadRegisteredTiles()
        => ScreenTileFilter.Registered(_visibility, caller: null, IsAttached ? Id.Brain.Value : string.Empty);

    private static CommandCatalogEntry[] BuildEntries(AppTile[] tiles)
    {
        var list = new List<CommandCatalogEntry>
        {
            new("row:new-chat", "New Chat", "Command", BrandAssets.App("chat"), NewChatShortcut, new Intent(IntentKind.OpenWindow, "new-chat"), "new chat conversation assistant"),
            new("row:settings-ai", "Settings · AI & Providers", "Setting", BrandAssets.App("settings"), "Enter", new Intent(IntentKind.OpenSettings, "ai"), "ai models providers ollama openai google"),
            new("row:app-settings", "Settings", "Setting", BrandAssets.App("settings"), SettingsShortcut, new Intent(IntentKind.OpenSettings, null), "settings preferences profile"),
        };

        // Command Center does not list itself, and Settings already has its own row above.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "console", "settings" };
        list.AddRange(tiles.Where(t => !string.IsNullOrWhiteSpace(t.Id) && seen.Add(t.Id)).Select(ToCatalogEntry));
        return [.. list];
    }

    private static CommandCatalogEntry ToCatalogEntry(AppTile tile)
    {
        var id = tile.Id.Trim().ToLowerInvariant();
        var title = string.IsNullOrWhiteSpace(tile.Title) ? tile.Id : tile.Title;
        var category = tile.Category ?? "App";
        var brand = id.EndsWith("craft", StringComparison.OrdinalIgnoreCase) || string.Equals(id, "sculta", StringComparison.OrdinalIgnoreCase)
            ? BrandAssets.Studio(id)
            : BrandAssets.App(id);
        return new CommandCatalogEntry(
            Key: $"row:app-{id}",
            Title: title,
            Subtitle: tile.Preview ? PreviewSubtitle : category,
            BrandAsset: brand,
            TrailingBadge: "Enter",
            Intent: new Intent(IntentKind.OpenWindow, id),
            Keywords: $"{id} {title} {category} {tile.Description}");
    }

    private static List<Node> BuildRows(CommandCenterState s, CommandCatalogEntry[] entries, string trimmed)
    {
        var rows = new List<Node>();
        if (trimmed.Length == 0)
        {
            for (var i = 0; i < Math.Min(8, entries.Length); i++)
            {
                rows.Add(ToListItem(entries[i], selected: i == 0));
            }

            return rows;
        }

        if (trimmed.Contains("dark", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("theme", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("appearance", StringComparison.OrdinalIgnoreCase))
        {
            rows.Add(new SettingRow(
                "row:dark-mode",
                "Dark Mode",
                new Toggle("toggle:dark-mode", "Dark Mode", s.DarkMode, ScreenCommands.Sends(new CommandCenterToggleDark())),
                Description: "Setting · Appearance",
                Icon: "moon"));
        }

        var firstListItem = rows.Count == 0;
        foreach (var entry in entries)
        {
            if (entry.Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || entry.Subtitle.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || entry.Keywords.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                rows.Add(ToListItem(entry, selected: firstListItem));
                firstListItem = false;
            }
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListItem(
                Key: "row:ask-assistant",
                Title: $"Ask Assistant: \"{trimmed}\"",
                Subtitle: "Default Assistant Action",
                BrandAsset: BrandAssets.App("chat"),
                TrailingBadge: "Enter",
                Selected: true,
                Intent: new Intent(IntentKind.OpenWindow, $"ask:{trimmed}")));
        }

        return rows;
    }

    private static ListItem ToListItem(CommandCatalogEntry entry, bool selected)
        => new(
            Key: entry.Key,
            Title: entry.Title,
            Subtitle: entry.Subtitle,
            BrandAsset: entry.BrandAsset,
            TrailingBadge: entry.TrailingBadge,
            Selected: selected,
            Intent: entry.Intent);
}
