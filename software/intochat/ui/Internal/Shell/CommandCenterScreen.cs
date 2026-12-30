using IntoChat.Sdk.AI.Agents;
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
    private CommandCatalogEntry[] _entries = [];
    private ChatSearchHitDto[] _chatHits = [];
    private long _searchGeneration;
    private IGrainTimer? _searchDebounceTimer;
    private CancellationTokenSource? _detachedSearchCts;

    internal Func<string, CancellationToken, Task<ChatSearchResultDto>>? ChatSearchOverride { get; set; }
    internal TimeSpan SearchDebounceDelay { get; set; } = TimeSpan.FromMilliseconds(150);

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

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await HydrateEntriesAsync(cancellationToken);
        await ShowEphemeral(State);
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        CancelPendingSearch();
        return base.OnDeactivateAsync(reason, cancellationToken);
    }

    [On]
    public async Task Open(CommandCenterOpen _)
    {
        await HydrateEntriesAsync(CancellationToken.None);
        await ShowEphemeral(State);
    }

    [On]
    public async Task OnSearch(CommandCenterSearch msg)
    {
        ArgumentNullException.ThrowIfNull(msg);
        var query = msg.Value ?? string.Empty;
        IntoChatTelemetry.UiCommandCenterQueries.Add(1);

        var recent = State.RecentQueries ?? [];
        var trimmed = query.Trim();
        var generation = ++_searchGeneration;
        CancelPendingSearch();

        if (trimmed.Length > 0)
        {
            recent =
            [
                trimmed,
                .. recent.Where(q => !string.Equals(q, trimmed, StringComparison.OrdinalIgnoreCase)).Take(9),
            ];
        }
        else
        {
            _chatHits = [];
        }

        await ShowEphemeral(State with { Query = query, RecentQueries = recent });
        if (trimmed.Length > 0)
        {
            await ScheduleDebouncedChatSearchAsync(trimmed, generation);
        }
    }

    private void CancelPendingSearch()
    {
        _searchDebounceTimer?.Dispose();
        _searchDebounceTimer = null;
        _detachedSearchCts?.Cancel();
        _detachedSearchCts?.Dispose();
        _detachedSearchCts = null;
    }

    private Task ScheduleDebouncedChatSearchAsync(string query, long generation)
    {
        if (SearchDebounceDelay <= TimeSpan.Zero)
        {
            return ExecuteChatSearchAsync(query, generation);
        }

        if (IsAttached && GrainContext is not null)
        {
            _searchDebounceTimer = this.RegisterGrainTimer(
                static async (state, _) =>
                {
                    var (self, q, gen) = state;
                    self._searchDebounceTimer?.Dispose();
                    self._searchDebounceTimer = null;
                    await self.ExecuteChatSearchAsync(q, gen);
                },
                (this, query, generation),
                new GrainTimerCreationOptions
                {
                    DueTime = SearchDebounceDelay,
                    Period = Timeout.InfiniteTimeSpan,
                });
            return Task.CompletedTask;
        }

        var cts = new CancellationTokenSource();
        _detachedSearchCts = cts;
        _ = RunDetachedDebouncedChatSearchAsync(query, generation, cts.Token);
        return Task.CompletedTask;
    }

    private async Task RunDetachedDebouncedChatSearchAsync(string query, long generation, CancellationToken ct)
    {
        try
        {
            await Task.Delay(SearchDebounceDelay, ct);
            if (!ct.IsCancellationRequested)
            {
                await ExecuteChatSearchAsync(query, generation);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ExecuteChatSearchAsync(string query, long generation)
    {
        if (generation != _searchGeneration)
        {
            return;
        }

        ChatSearchHitDto[] hits = [];
        try
        {
            if (ChatSearchOverride is not null)
            {
                var result = await ChatSearchOverride(query, CancellationToken.None);
                hits = result.Hits;
            }
            else if (IsAttached)
            {
                var chatSearch = ResolveContract<IChatSearch>(ChatDefaults.HistoryId(Id.Brain));
                var result = await chatSearch.SearchAsync(query, ChatSearchScope.All, limit: 5);
                hits = result.Hits;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        if (generation != _searchGeneration)
        {
            return;
        }

        _chatHits = hits;
        await ShowEphemeral(State);
    }

    [On]
    public Task OnToggleDark(CommandCenterToggleDark _)
    {
        var nextDark = !State.DarkMode;
        return Show(State with { DarkMode = nextDark, LastAction = nextDark ? "dark-mode:on" : "dark-mode:off" });
    }

    protected override View Render(CommandCenterState s)
    {
        var entries = _entries.Length > 0 ? _entries : BuildEntriesFromRegistry();
        var trimmed = (s.Query ?? string.Empty).Trim();
        var items = BuildRows(s, entries, _chatHits, trimmed);

        return new View(
            "Command Center (Ctrl + /)",
            new CommandPalette(
                Key: "palette:command-center",
                Title: "Command Center",
                Query: s.Query ?? string.Empty,
                Items: items,
                Placeholder: "Search apps, settings, or ask Assistant...",
                ShortcutHint: "Ctrl + /",
                BrandAsset: BrandAssets.App("command_center"),
                OnQueryChanged: Sends(new CommandCenterSearch()),
                AutoFocus: true,
                TabIndex: 0));
    }

    private async Task HydrateEntriesAsync(CancellationToken ct)
    {
        var list = new List<CommandCatalogEntry>
        {
            new("row:new-chat", "New Chat", "Command", BrandAssets.App("chat"), "Ctrl+N", new Intent(IntentKind.OpenWindow, "new-chat"), "new chat conversation assistant"),
            new("row:settings-ai", "Settings · AI & Providers", "Setting", BrandAssets.App("settings"), "Enter", new Intent(IntentKind.OpenSettings, "ai"), "ai models providers ollama openai google"),
            new("row:app-settings", "Settings", "Setting", BrandAssets.App("settings"), "Ctrl+,", new Intent(IntentKind.OpenSettings, null), "settings preferences profile"),
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "console", "settings" };
        var loadedFromInstalled = false;

        if (IsAttached)
        {
            try
            {
                var installed = await ResolveContract<IInstalledApps>(new NeuronId(Id.Brain, "apps.installed", IInstalledApps.DefaultKey)).List().WaitAsync(ct);
                foreach (var tile in installed)
                {
                    if (string.IsNullOrWhiteSpace(tile.Id) || !seen.Add(tile.Id))
                    {
                        continue;
                    }

                    loadedFromInstalled = true;
                    list.Add(ToCatalogEntry(tile.Id, tile.Title, tile.Category ?? "App", tile.Description));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        if (!loadedFromInstalled)
        {
            foreach (var entry in BuildEntriesFromRegistry())
            {
                if (seen.Add(entry.Key))
                {
                    list.Add(entry);
                }
            }
        }

        _entries = [.. list];
    }

    private static CommandCatalogEntry[] BuildEntriesFromRegistry()
    {
        var list = new List<CommandCatalogEntry>
        {
            new("row:new-chat", "New Chat", "Command", BrandAssets.App("chat"), "Ctrl+N", new Intent(IntentKind.OpenWindow, "new-chat"), "new chat conversation assistant"),
            new("row:settings-ai", "Settings · AI & Providers", "Setting", BrandAssets.App("settings"), "Enter", new Intent(IntentKind.OpenSettings, "ai"), "ai models providers ollama openai google"),
            new("row:app-settings", "Settings", "Setting", BrandAssets.App("settings"), "Ctrl+,", new Intent(IntentKind.OpenSettings, null), "settings preferences profile"),
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "console", "settings" };
        foreach (var (_, factory) in ScreenPackageRegistry.Registered)
        {
            var bundle = factory();
            var id = bundle.Name;
            if (string.IsNullOrWhiteSpace(id) || bundle.Manifest.Headless || !seen.Add(id))
            {
                continue;
            }

            list.Add(ToCatalogEntry(id, string.IsNullOrWhiteSpace(bundle.Manifest.Title) ? id : bundle.Manifest.Title, bundle.Manifest.Category ?? "App", bundle.Manifest.Description));
        }

        foreach (var (id, tileFactory) in ScreenPackageRegistry.RegisteredTiles.OrderBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
            {
                continue;
            }

            var tile = tileFactory();
            list.Add(ToCatalogEntry(tile.Id, string.IsNullOrWhiteSpace(tile.Title) ? tile.Id : tile.Title, tile.Category ?? "Studio", tile.Description));
        }

        return [.. list];
    }

    private static CommandCatalogEntry ToCatalogEntry(string id, string title, string category, string? description)
    {
        var norm = id.Trim().ToLowerInvariant();
        var isSettings = string.Equals(norm, "settings", StringComparison.OrdinalIgnoreCase);
        var intent = isSettings ? new Intent(IntentKind.OpenSettings, null) : new Intent(IntentKind.OpenWindow, norm);
        var brand = norm.EndsWith("craft", StringComparison.OrdinalIgnoreCase) || string.Equals(norm, "sculta", StringComparison.OrdinalIgnoreCase)
            ? BrandAssets.Studio(norm)
            : BrandAssets.App(norm);
        return new CommandCatalogEntry(
            Key: $"row:app-{norm}",
            Title: title,
            Subtitle: category,
            BrandAsset: brand,
            TrailingBadge: isSettings ? "Ctrl+," : "Enter",
            Intent: intent,
            Keywords: $"{norm} {title} {category} {description}");
    }

    private static List<Node> BuildRows(CommandCenterState s, CommandCatalogEntry[] entries, ChatSearchHitDto[] chatHits, string trimmed)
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

        if (chatHits.Length > 0)
        {
            rows.Add(new Text("CHATS") { Role = TextRole.Overline, Tone = "muted" });
            foreach (var hit in chatHits)
            {
                var target = string.IsNullOrWhiteSpace(hit.EntryId)
                    ? $"chat:{hit.ThreadId}"
                    : $"chat:{hit.ThreadId}|{hit.EntryId}";
                rows.Add(new ListItem(
                    Key: $"row:chat-{hit.ThreadId}",
                    Title: hit.ThreadTitle,
                    Subtitle: hit.Snippet,
                    BrandAsset: BrandAssets.App("chat"),
                    TrailingBadge: hit.Archived ? "Archived" : "Chat",
                    TrailingTone: hit.Archived ? "warning" : "neutral",
                    Selected: firstListItem,
                    Intent: new Intent(IntentKind.OpenWindow, target)));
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
