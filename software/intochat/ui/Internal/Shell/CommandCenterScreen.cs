using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.UI.Internal.Shell;

[Signal("console.open")]
public sealed partial record CommandCenterOpen : Signal;

[Signal("console.search")]
public sealed partial record CommandCenterSearch(string Value = "") : Signal;

[Signal("console.select")]
public sealed partial record CommandCenterSelect(string Value = "") : Signal;

[Signal("console.toggle-dark")]
public sealed partial record CommandCenterToggleDark : Signal;

[Signal("console.ask-assistant")]
public sealed partial record CommandCenterAskAssistant(string Query = "") : Signal;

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
    string Action,
    string Keywords);

[GrainType("app.console")]
[Screen("app.console", Title = "Command Center", Icon = "terminal", Category = "System", Dock = 1)]
internal sealed partial class CommandCenterScreen : Screen<CommandCenterState>
{
    private static readonly CommandCatalogEntry[] CuratedSuggestions =
    [
        new("row:profile", "Owner Profile & 2FA", "Profile", "assets/icons/apps/profile.png", "Enter", "open:settings/people", "profile owner 2fa account identity"),
        new("row:settings-artcraft", "Settings · ArtCraft Direct Save", "Setting", "assets/icons/apps/settings.png", "Ctrl+,", "open:settings/artcraft", "settings artcraft direct save preferences"),
        new("row:recent-book1", "GridCraft — Book1.xlsx", "Recent File", "assets/brands/artcraft/gridcraft.png", "Enter", "open:gridcraft", "gridcraft book1 xlsx spreadsheet recent file"),
        new("row:devtools", "DevTools · Aspire & Orleans", "App", "assets/icons/apps/devtools.png", "Enter", "open:devtools", "devtools aspire orleans launchpad stack"),
    ];

    private static readonly CommandCatalogEntry[] AllEntries =
    [
        .. CuratedSuggestions,
        new("row:marketplace-dark", "Marketplace · Dark Themes", "App", "assets/icons/apps/marketplace.png", "Enter", "open:marketplace", "dark theme appearance marketplace store"),
        new("row:file-dark-tokens", "dark_tokens.json", "File · Workspace", "assets/icons/apps/files.png", "Enter", "open:files", "dark tokens json file workspace"),
        new("row:app-chat", "Chat & Assistant", "App", "assets/icons/apps/chat.png", "Enter", "open:chat", "chat assistant message"),
        new("row:app-settings", "Settings", "App", "assets/icons/apps/settings.png", "Ctrl+,", "open:settings", "settings preferences configuration"),
        new("row:app-marketplace", "Marketplace", "App", "assets/icons/apps/marketplace.png", "Enter", "open:marketplace", "marketplace apps store plugins connectors"),
        new("row:app-files", "Files Explorer", "App", "assets/icons/apps/files.png", "Enter", "open:files", "files explorer drive storage"),
        new("row:app-notes", "Notes", "App", "assets/icons/apps/notes.png", "Enter", "open:notes", "notes journal markdown"),
        new("row:app-tasks", "Tasks", "App", "assets/icons/apps/tasks.png", "Enter", "open:tasks", "tasks todo kanban"),
        new("row:app-spaces", "Spaces", "App", "assets/icons/apps/spaces.png", "Enter", "open:spaces", "spaces channels team"),
        new("row:app-markdraw", "Markdraw", "App", "assets/icons/apps/markdraw.png", "Enter", "open:markdraw", "markdraw whiteboard diagram"),
        new("row:app-calculator", "Calculator", "App", "assets/icons/apps/calculator.png", "Enter", "open:calculator", "calculator math"),
        new("row:app-data-studio", "Data Studio", "App", "assets/icons/apps/data_studio.png", "Enter", "open:data-studio", "data studio sql postgres sqlite qdrant clickhouse"),
        new("row:app-memory", "Brain Memory", "App", "assets/icons/apps/brain.png", "Enter", "open:memory", "brain memory episodic knowledge"),
        new("row:app-calls", "Calls", "App", "assets/icons/apps/calls.png", "Enter", "open:calls", "calls voice video meeting"),
        new("row:app-browser", "Arc Browser", "App", "assets/icons/apps/browser.png", "Enter", "open:browser", "browser web arc"),
        new("row:app-gallery", "Smart Gallery", "App", "assets/icons/apps/gallery.png", "Enter", "open:gallery", "gallery photos media"),
        new("row:app-mesh", "Mesh Devices", "App", "assets/icons/apps/mesh_devices.png", "Enter", "open:mesh", "mesh devices nodes pairing"),
        new("row:app-vault", "Secure Vault", "App", "assets/icons/apps/vault.png", "Enter", "open:vault-prompt", "vault secrets passwords"),
        new("row:studio-figcraft", "FigCraft", "Studio", "assets/brands/artcraft/figcraft.png", "Enter", "open:figcraft", "figcraft design studio"),
        new("row:studio-effectcraft", "EffectCraft", "Studio", "assets/brands/artcraft/effectcraft.png", "Enter", "open:effectcraft", "effectcraft motion lottie studio"),
    ];

    [ActivatorUtilitiesConstructor]
    public CommandCenterScreen(
        [PersistentState("command-center", "brain-state")] IPersistentState<CommandCenterState> state)
        : base(state)
    {
    }

    internal CommandCenterScreen()
        : this(new InMemoryPersistentState<CommandCenterState>())
    {
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<CommandCenterScreen>(
        "console",
        "1.0.0",
        description: "Command Center (Ctrl + /) launcher, settings search, and Ask Assistant dispatch.",
        operations:
        [
            new("open", "Open Command Center."),
            new("search", "Search apps, files, settings, or ask Assistant."),
        ]);

    [On]
    public Task Open(CommandCenterOpen _) => Show(State);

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

        return Show(State with { Query = query, RecentQueries = recent });
    }

    [On]
    public Task OnToggleDark(CommandCenterToggleDark _)
    {
        var nextDark = !State.DarkMode;
        return Show(State with { DarkMode = nextDark, LastAction = nextDark ? "dark-mode:on" : "dark-mode:off" });
    }

    [On]
    public Task OnSelect(CommandCenterSelect msg)
    {
        ArgumentNullException.ThrowIfNull(msg);
        return Show(State with { LastAction = msg.Value ?? string.Empty });
    }

    [On]
    public Task OnAskAssistant(CommandCenterAskAssistant msg)
    {
        ArgumentNullException.ThrowIfNull(msg);
        var query = string.IsNullOrWhiteSpace(msg.Query) ? State.Query.Trim() : msg.Query.Trim();
        IntoChatTelemetry.UiCommandCenterQueries.Add(1);
        return Show(State with { LastAction = $"ask:{query}" });
    }

    protected override View Render(CommandCenterState s)
    {
        var trimmed = (s.Query ?? string.Empty).Trim();
        var items = BuildRows(s, trimmed);

        var children = new List<Node>(items.Count + 2)
        {
            Ui.HStack(
                Space.Sm,
                Ui.BrandIcon("icon:command-center", "assets/icons/apps/command_center.png", size: 22, isAppTile: true),
                Ui.Heading("Command Center", 3),
                Ui.KeyCap("Ctrl + /")),
            Ui.TextBox(
                "textbox:query",
                "Command Center",
                new CommandCenterSearch(),
                kind: TextBoxKind.Search,
                value: s.Query,
                placeholder: "Search apps, files, settings, or ask Assistant...",
                liveChange: true),
        };
        children.AddRange(items);

        return new View("Command Center (Ctrl + /)", Ui.VStack(Space.Sm, [.. children]));
    }

    private static List<Node> BuildRows(CommandCenterState s, string trimmed)
    {
        var rows = new List<Node>();
        if (trimmed.Length == 0)
        {
            for (var i = 0; i < CuratedSuggestions.Length; i++)
            {
                rows.Add(ToListItem(CuratedSuggestions[i], selected: i == 0));
            }
            return rows;
        }

        if (trimmed.Contains("dark", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("theme", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("appearance", StringComparison.OrdinalIgnoreCase))
        {
            rows.Add(Ui.SettingRow(
                "row:dark-mode",
                "Dark Mode",
                Ui.Toggle("toggle:dark-mode", "Dark Mode", s.DarkMode, new CommandCenterToggleDark()),
                description: "Setting · Appearance",
                icon: "moon"));
        }

        var firstListItem = rows.Count == 0;
        foreach (var entry in AllEntries)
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
            rows.Add(Ui.ListItem(
                key: "row:ask-assistant",
                title: $"Ask Assistant: \"{trimmed}\"",
                subtitle: "Default Assistant Action",
                brandAsset: "assets/icons/apps/chat.png",
                trailingBadge: "Enter",
                selected: true,
                onSelect: new CommandCenterAskAssistant(trimmed)));
        }

        return rows;
    }

    private static ListItem ToListItem(CommandCatalogEntry entry, bool selected)
        => Ui.ListItem(
            key: entry.Key,
            title: entry.Title,
            subtitle: entry.Subtitle,
            brandAsset: entry.BrandAsset,
            trailingBadge: entry.TrailingBadge,
            selected: selected,
            onSelect: new CommandCenterSelect(entry.Action));
}
