using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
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
        new("row:profile", "Owner Profile & 2FA", "Profile", BrandAssets.App("profile"), "Enter", "open:settings/people", "profile owner 2fa account identity"),
        new("row:settings-artcraft", "Settings · ArtCraft Direct Save", "Setting", BrandAssets.App("settings"), "Ctrl+,", "open:settings/artcraft", "settings artcraft direct save preferences"),
        new("row:recent-book1", "GridCraft — Book1.xlsx", "Recent File", BrandAssets.Studio("gridcraft"), "Enter", "open:gridcraft", "gridcraft book1 xlsx spreadsheet recent file"),
        new("row:devtools", "DevTools · Aspire & Orleans", "App", BrandAssets.App("devtools"), "Enter", "open:devtools", "devtools aspire orleans launchpad stack"),
    ];

    private static readonly CommandCatalogEntry[] AllEntries =
    [
        .. CuratedSuggestions,
        new("row:marketplace-dark", "Marketplace · Dark Themes", "App", BrandAssets.App("marketplace"), "Enter", "open:marketplace", "dark theme appearance marketplace store"),
        new("row:file-dark-tokens", "dark_tokens.json", "File · Workspace", BrandAssets.App("files"), "Enter", "open:files", "dark tokens json file workspace"),
        new("row:app-chat", "Chat & Assistant", "App", BrandAssets.App("chat"), "Enter", "open:chat", "chat assistant message"),
        new("row:app-settings", "Settings", "App", BrandAssets.App("settings"), "Ctrl+,", "open:settings", "settings preferences configuration"),
        new("row:app-marketplace", "Marketplace", "App", BrandAssets.App("marketplace"), "Enter", "open:marketplace", "marketplace apps store plugins connectors"),
        new("row:app-files", "Files Explorer", "App", BrandAssets.App("files"), "Enter", "open:files", "files explorer drive storage"),
        new("row:app-notes", "Notes", "App", BrandAssets.App("notes"), "Enter", "open:notes", "notes journal markdown"),
        new("row:app-tasks", "Tasks", "App", BrandAssets.App("tasks"), "Enter", "open:tasks", "tasks todo kanban"),
        new("row:app-spaces", "Spaces", "App", BrandAssets.App("spaces"), "Enter", "open:spaces", "spaces channels team"),
        new("row:app-markdraw", "Markdraw", "App", BrandAssets.App("markdraw"), "Enter", "open:markdraw", "markdraw whiteboard diagram"),
        new("row:app-calculator", "Calculator", "App", BrandAssets.App("calculator"), "Enter", "open:calculator", "calculator math"),
        new("row:app-data-studio", "Data Studio", "App", BrandAssets.App("data_studio"), "Enter", "open:data-studio", "data studio sql postgres sqlite qdrant clickhouse"),
        new("row:app-memory", "Brain Memory", "App", BrandAssets.App("brain"), "Enter", "open:memory", "brain memory episodic knowledge"),
        new("row:app-calls", "Calls", "App", BrandAssets.App("calls"), "Enter", "open:calls", "calls voice video meeting"),
        new("row:app-browser", "Arc Browser", "App", BrandAssets.App("browser"), "Enter", "open:browser", "browser web arc"),
        new("row:app-gallery", "Smart Gallery", "App", BrandAssets.App("gallery"), "Enter", "open:gallery", "gallery photos media"),
        new("row:app-mesh", "Mesh Devices", "App", BrandAssets.App("mesh_devices"), "Enter", "open:mesh", "mesh devices nodes pairing"),
        new("row:app-vault", "Secure Vault", "App", BrandAssets.App("vault"), "Enter", "open:vault-prompt", "vault secrets passwords"),
        new("row:studio-figcraft", "FigCraft", "Studio", BrandAssets.Studio("figcraft"), "Enter", "open:figcraft", "figcraft design studio"),
        new("row:studio-effectcraft", "EffectCraft", "Studio", BrandAssets.Studio("effectcraft"), "Enter", "open:effectcraft", "effectcraft motion lottie studio"),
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
            Layout.HStack(
                Space.Sm,
                new BrandIcon("icon:command-center", "assets/icons/apps/command_center.png", Size: 22, IsAppTile: true),
                new Heading("Command Center", 3),
                new Badge("AutoFocus [0]", "accent"),
                new KeyCap("Ctrl + /")),
            new TextBox(
                "textbox:query",
                "Command Center",
                Kind: TextBoxKind.Search,
                Value: s.Query,
                Placeholder: "Search apps, files, settings, or ask Assistant...",
                OnSubmit: Sends(new CommandCenterSearch()),
                LiveChange: true),
        };
        children.AddRange(items);

        return new View("Command Center (Ctrl + /)", Layout.VStack(Space.Sm, [.. children]));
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
            rows.Add(new SettingRow(
                "row:dark-mode",
                "Dark Mode",
                new Toggle("toggle:dark-mode", "Dark Mode", s.DarkMode, ScreenCommands.Sends(new CommandCenterToggleDark())),
                Description: "Setting · Appearance",
                Icon: "moon"));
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
            rows.Add(new ListItem(
                Key: "row:ask-assistant",
                Title: $"Ask Assistant: \"{trimmed}\"",
                Subtitle: "Default Assistant Action",
                BrandAsset: "assets/icons/apps/chat.png",
                TrailingBadge: "Enter",
                Selected: true,
                OnSelect: ScreenCommands.Sends(new CommandCenterAskAssistant(trimmed))));
        }

        return rows;
    }

    private static ListItem ToListItem(CommandCatalogEntry entry, bool selected)
        => new ListItem(
            Key: entry.Key,
            Title: entry.Title,
            Subtitle: entry.Subtitle,
            BrandAsset: entry.BrandAsset,
            TrailingBadge: entry.TrailingBadge,
            Selected: selected,
            OnSelect: ScreenCommands.Sends(new CommandCenterSelect(entry.Action)));
}
