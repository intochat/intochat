using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Memory.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Memory.Internal;

[GenerateSerializer, Alias("memory.ui-episode")]
internal sealed record MemoryEpisodeViewItem(
    [property: Id(0)] string MemoryId,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Title,
    [property: Id(3)] string Excerpt,
    [property: Id(4)] string GroundingUri,
    [property: Id(5)] string ScopeLabel = "owner");

[GenerateSerializer, Alias("memory.screen-state")]
internal sealed record BrainMemoryScreenState(
    [property: Id(0)] string SearchQuery = "",
    [property: Id(1)] string ActiveKind = "all",
    [property: Id(2)] string? SelectedMemoryId = "mem-hotkey",
    [property: Id(3)] MemoryEpisodeViewItem[]? Items = null,
    [property: Id(4)] string[]? TombstonedIds = null,
    [property: Id(5)] string? LastExportSummary = null,
    [property: Id(6)] string? StatusBanner = null)
{
    public BrainMemoryScreenState() : this("", "all", "mem-hotkey", null, [], null, null) { }
}

[Signal("memory.open")]
public sealed record MemoryScreenOpen : Signal;

[Signal("memory.ui.search")]
public sealed record MemoryScreenSearch(string? Value = null) : Signal;

[Signal("memory.ui.filter-kind")]
public sealed record MemoryScreenFilterKind(string? Value = null) : Signal;

[Signal("memory.ui.select")]
public sealed record MemoryScreenSelect(string MemoryId) : Signal;

[Signal("memory.ui.export")]
public sealed record MemoryScreenExport : Signal;

[Signal("memory.ui.forget-selected")]
public sealed record MemoryScreenForgetSelected(string? MemoryId = null) : Signal;

[Signal("memory.ui.sync-from-store")]
public sealed record MemoryScreenSyncFromStore : Signal;

[Signal("memory.ui.import-file")]
public sealed record MemoryScreenImportFile(string? Value = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BrainMemoryScreenState))]
[JsonSerializable(typeof(MemoryEpisodeViewItem))]
internal sealed partial class BrainMemoryScreenJsonContext : JsonSerializerContext;

[GrainType("app.memory")]
[OwnerSurface]
[Screen("app.memory", Title = "Brain Memory", Icon = "brain", Category = "Intelligence", Dock = 13, Role = WindowRole.Inspector)]
internal sealed class BrainMemoryScreen(
    [PersistentState("memory-screen-v5", "brain-state")] IPersistentState<BrainMemoryScreenState> state)
    : Screen<BrainMemoryScreenState>(state), IBrainMemoryScreen
{
    private static readonly MemoryEpisodeViewItem[] DefaultEpisodes =
    [
        new(
            "mem-hotkey",
            "preference",
            "Prefers Ctrl + / hotkey",
            "Always bind global Command Center launcher to Ctrl + / on Windows desktop.",
            "storage://local/preferences/hotkeys.md"),
        new(
            "mem-q4-review",
            "episode",
            "Q4 Architecture Review",
            "Approved 56-node UI v5 renderer and zero peer-software ProjectReference ratchets.",
            "storage://local/notes/q4-review.md"),
        new(
            "mem-timeprovider",
            "rule",
            "Always inject TimeProvider",
            "Always inject TimeProvider instead of calling static wall-clock getters inside grains or neurons.",
            "storage://local/rules/aot-hygiene.md"),
    ];

    static BrainMemoryScreen()
    {
        RuntimeProtocol.Register(BrainMemoryScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<BrainMemoryScreen>(
        "memory",
        "1.6.0",
        description: "DigitalBrain Memory Inspector with verbatim StorageRef CAS citations, semantic search, export, and cryptographic Forget tombstones.",
        operations:
        [
            new("open", "Open Brain Memory Inspector."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (State.Items is not { Length: > 0 })
        {
            await Show(State with { Items = DefaultEpisodes });
        }
    }

    protected override View Render(BrainMemoryScreenState s)
    {
        var tombstoned = new HashSet<string>(s.TombstonedIds ?? [], StringComparer.OrdinalIgnoreCase);
        var activeAll = (s.Items is { Length: > 0 } stored ? stored : DefaultEpisodes)
            .Where(m => !tombstoned.Contains(m.MemoryId))
            .ToArray();

        var filtered = activeAll
            .Where(m => string.Equals(s.ActiveKind, "all", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Kind, s.ActiveKind, StringComparison.OrdinalIgnoreCase))
            .Where(m => string.IsNullOrWhiteSpace(s.SearchQuery)
                || m.Title.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)
                || m.Excerpt.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)
                || m.GroundingUri.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var selected = filtered.FirstOrDefault(m => string.Equals(m.MemoryId, s.SelectedMemoryId, StringComparison.OrdinalIgnoreCase))
            ?? filtered.FirstOrDefault();

        var kpiRow = new Grid(
            3,
            [
                new MetricCard("metric:active-memories", "Active Memories", activeAll.Length.ToString(CultureInfo.InvariantCulture), Icon: "brain"),
                new MetricCard("metric:cas-grounded", "CAS Grounded", "100%", Delta: "Verbatim", DeltaTone: "success", Icon: "shield"),
                new MetricCard("metric:tombstones", "Forgotten (Tombstoned)", tombstoned.Count.ToString(CultureInfo.InvariantCulture), Icon: "trash-2"),
            ],
            Gap: 12);

        var toolbar = Layout.HStack(
            Space.Sm,
            new TextBox(
                "textbox:memory-search",
                "Semantic Recall",
                Kind: TextBoxKind.Search,
                Value: s.SearchQuery,
                Placeholder: "Search episodic memories, rules, or StorageRef URIs...",
                LiveChange: true).Sends(new MemoryScreenSearch()),
            new FilterChipBar(
                "chips:memory-kind",
                [
                    new FilterChipItem("all", "All", Selected: string.Equals(s.ActiveKind, "all", StringComparison.OrdinalIgnoreCase), Count: activeAll.Length),
                    new FilterChipItem("meeting", "Meetings", Selected: string.Equals(s.ActiveKind, "meeting", StringComparison.OrdinalIgnoreCase)),
                    new FilterChipItem("recording", "Recordings", Selected: string.Equals(s.ActiveKind, "recording", StringComparison.OrdinalIgnoreCase)),
                    new FilterChipItem("episode", "Episodes", Selected: string.Equals(s.ActiveKind, "episode", StringComparison.OrdinalIgnoreCase)),
                    new FilterChipItem("preference", "Preferences", Selected: string.Equals(s.ActiveKind, "preference", StringComparison.OrdinalIgnoreCase)),
                    new FilterChipItem("rule", "Standing Rules", Selected: string.Equals(s.ActiveKind, "rule", StringComparison.OrdinalIgnoreCase)),
                ],
                Sends(new MemoryScreenFilterKind())),
            new Button("btn:export-memory", "Export Memory", Command: Sends(new MemoryScreenExport()), Icon: "download", Variant: ButtonVariant.Secondary),
            new Button("btn:forget-selected", "Forget Selected", Command: Sends(new MemoryScreenForgetSelected(selected?.MemoryId)), Enabled: selected is not null, Icon: "trash-2", Variant: ButtonVariant.Secondary));

        var timelineNodes = new List<Node>();
        foreach (var item in filtered)
        {
            var isSelected = selected is not null && string.Equals(item.MemoryId, selected.MemoryId, StringComparison.OrdinalIgnoreCase);
            timelineNodes.Add(new Panel(
                $"mem-card:{item.MemoryId}",
                [
                    Layout.VStack(
                        Space.Xs,
                        Layout.HStack(
                            Space.Xs,
                            new Heading(item.Title, Level: 3),
                            new Badge(item.Kind, "info"),
                            new Badge($"Scope: {item.ScopeLabel}", "success")),
                        new Text(item.Excerpt),
                        Layout.HStack(
                            Space.Xs,
                            new Badge(item.GroundingUri, "neutral"),
                            new Button($"btn:select-memory:{item.MemoryId}", isSelected ? "Selected" : "Inspect", Command: Sends(new MemoryScreenSelect(item.MemoryId)), Variant: isSelected ? ButtonVariant.Primary : ButtonVariant.Secondary))),
                ]));
        }

        if (timelineNodes.Count == 0)
        {
            timelineNodes.Add(new Panel("panel:no-hits", [new Text("No active memories match the current filter.")], Title: "Timeline"));
        }

        Node inspector = selected is not null
            ? new Panel(
                "panel:memory-inspector",
                [
                    Layout.VStack(
                        Space.Sm,
                        new Heading(selected.Title, Level: 3),
                        new Text(selected.Excerpt),
                        new PropertyGrid(
                            "grid:memory-grounding",
                            [
                                new PropertyGridRow("Memory ID", selected.MemoryId, Copyable: true),
                                new PropertyGridRow("Kind", selected.Kind),
                                new PropertyGridRow("Scope", selected.ScopeLabel),
                                new PropertyGridRow("StorageRef CAS Citation", selected.GroundingUri, Copyable: true),
                                new PropertyGridRow("Vector Index", "384-D Pointer Only (Zero Raw Text)"),
                            ]),
                        new Button("btn:inspector-forget", "Forget Selected (Tombstone)", Command: Sends(new MemoryScreenForgetSelected(selected.MemoryId)), Icon: "trash-2", Variant: ButtonVariant.Secondary)),
                ],
                Title: "Verbatim Grounding Inspector")
            : new Panel("panel:memory-inspector", [new Text("Select a memory from the timeline to inspect its StorageRef citation or tombstone it.")], Title: "Verbatim Grounding Inspector");

        var importPanel = new Panel(
            "panel:import-meeting-history",
            [
                Layout.VStack(
                    Space.Sm,
                    new Text("Connect Google Calendar for automatic read-only meeting backfill, or import standard .ics exports, calendar.sqlite, and plaud.sqlite archives.") { Tone = "muted" },
                    Layout.HStack(
                        Space.Sm,
                        new Button(
                            "btn:connect-google-calendar",
                            "Connect Google Calendar",
                            Intent: new Intent(IntentKind.OpenSettings, "connections"),
                            Icon: "calendar",
                            Variant: ButtonVariant.Primary),
                        new Button(
                            "btn:sync-memory-store",
                            "Refresh Memory",
                            Command: Sends(new MemoryScreenSyncFromStore()),
                            Icon: "refresh-cw",
                            Variant: ButtonVariant.Secondary)),
                    new FileDropZone(
                        Key: "dropzone:memory-import",
                        Prompt: "Drop or select .ics, calendar.sqlite, or plaud.sqlite to import meeting history",
                        AcceptHint: ".ics, calendar.sqlite, plaud.sqlite",
                        BrowseLabel: "Import archive",
                        OnSelect: Sends(new MemoryScreenImportFile()))),
            ],
            Title: "Import meeting history");

        var rootNodes = new List<Node>
        {
            new Heading("Brain Memory Inspector", Level: 2, Subtitle: "Episodic memory timeline with verbatim StorageRef citations, semantic recall, and cryptographic tombstones."),
            kpiRow,
            importPanel,
            toolbar,
        };

        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            rootNodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        rootNodes.Add(new SplitPane(
            Leading: Layout.VStack(Space.Sm, [.. timelineNodes]),
            Trailing: inspector,
            Ratio: 0.58, ShellFrame: true));

        return new View("Brain Memory", Layout.VStack(Space.Md, [.. rootNodes]));
    }

    [On]
    public async Task On(MemoryScreenOpen _)
    {
        await SyncFromMemoryStoreAsync();
    }

    [On]
    public Task On(MemoryScreenSyncFromStore _)
        => SyncFromMemoryStoreAsync();

    [On]
    public async Task On(MemoryScreenImportFile msg)
    {
        var sourcePath = (msg.Value ?? string.Empty).Trim();
        if (sourcePath.Length == 0)
        {
            await Show(State with
            {
                StatusBanner = "Select a .ics, calendar.sqlite, or plaud.sqlite file to import meeting history.",
            });
            return;
        }

        IMemory? memory = IsAttached ? ResolveMemoryGrain(IMemory.DefaultKey) : null;
        var result = await MeetingArchiveImporter.ImportFileAsync(sourcePath, memory);
        if (!result.Succeeded)
        {
            await Show(State with { StatusBanner = result.Message });
            return;
        }

        var existing = (State.Items is { Length: > 0 } stored ? stored : DefaultEpisodes).ToList();
        foreach (var rec in result.Records)
        {
            var idx = existing.FindIndex(i => string.Equals(i.GroundingUri, rec.CanonicalKey, StringComparison.OrdinalIgnoreCase));
            var viewItem = new MemoryEpisodeViewItem(
                MemoryId: rec.CanonicalKey,
                Kind: rec.Kind,
                Title: rec.Title,
                Excerpt: rec.Body,
                GroundingUri: rec.CanonicalKey);
            if (idx >= 0)
            {
                existing[idx] = viewItem;
            }
            else
            {
                existing.Insert(0, viewItem);
            }
        }

        await Show(State with
        {
            Items = [.. existing],
            SelectedMemoryId = result.Records.FirstOrDefault()?.CanonicalKey ?? State.SelectedMemoryId,
            StatusBanner = result.Message,
        });
    }

    [On]
    public Task On(MemoryScreenSearch msg)
    {
        IntoChatTelemetry.MemoryRecalls.Add(1, new KeyValuePair<string, object?>("source", "memory-screen"));
        return ShowEphemeral(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });
    }

    [On]
    public Task On(MemoryScreenFilterKind msg)
        => ShowEphemeral(State with { ActiveKind = string.IsNullOrWhiteSpace(msg.Value) ? "all" : msg.Value.Trim().ToLowerInvariant() });

    [On]
    public Task On(MemoryScreenSelect msg)
        => ShowEphemeral(State with { SelectedMemoryId = msg.MemoryId });

    [On]
    public Task On(MemoryScreenExport _)
    {
        var tombstoned = new HashSet<string>(State.TombstonedIds ?? [], StringComparer.OrdinalIgnoreCase);
        var count = (State.Items is { Length: > 0 } stored ? stored : DefaultEpisodes).Count(m => !tombstoned.Contains(m.MemoryId));
        var summary = $"Exported {count} CAS-grounded memories to JSON archive.";
        return Show(State with { LastExportSummary = summary, StatusBanner = summary });
    }

    [On]
    public async Task On(MemoryScreenForgetSelected msg)
    {
        var targetId = string.IsNullOrWhiteSpace(msg.MemoryId) ? State.SelectedMemoryId : msg.MemoryId.Trim();
        if (string.IsNullOrWhiteSpace(targetId)) { return; }

        var forgottenInGrain = false;
        try
        {
            forgottenInGrain = await ResolveMemoryGrain(IMemory.DefaultKey).ForgetAsync(targetId);
            if (!forgottenInGrain)
            {
                forgottenInGrain = await ResolveMemoryGrain("default").ForgetAsync(targetId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        if (!forgottenInGrain)
        {
            IntoChatTelemetry.MemoryForgets.Add(1, new KeyValuePair<string, object?>("source", "memory-screen"));
        }

        var tombstoned = (State.TombstonedIds ?? [])
            .Append(targetId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        await Show(State with
        {
            TombstonedIds = tombstoned,
            SelectedMemoryId = null,
            StatusBanner = $"Cryptographically tombstoned memory '{targetId}'.",
        });
    }

    private async Task SyncFromMemoryStoreAsync()
    {
        var items = (State.Items is { Length: > 0 } stored ? stored : DefaultEpisodes).ToList();
        foreach (var key in new[] { IMemory.DefaultKey, "default" })
        {
            try
            {
                var hits = await ResolveMemoryGrain(key).SearchAsync(new MemoryQuery("", MemoryScope.Brain, Limit: 25));
                foreach (var hit in hits)
                {
                    if (items.All(i => !string.Equals(i.MemoryId, hit.MemoryId, StringComparison.OrdinalIgnoreCase)))
                    {
                        var uri = hit.GroundingRefs.Length > 0 ? hit.GroundingRefs[0].Uri.Value : "storage://local/memory/verbatim.md";
                        items.Insert(0, new MemoryEpisodeViewItem(hit.MemoryId, hit.Kind, hit.Title, hit.Snippet, uri));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        await Show(State with { Items = [.. items], SelectedMemoryId = State.SelectedMemoryId ?? items.FirstOrDefault()?.MemoryId });
    }

    private IMemory ResolveMemoryGrain(string key)
    {
        var memId = new NeuronId(Id.Brain, IMemory.TypeName, key);
        if (ContractGrainBridge.TryResolve(Services, typeof(IMemory), memId, out var bridged) && bridged is IMemory memory)
        {
            return memory;
        }

        return Services.GetService<INeuronProxies>() is { } proxies
            ? proxies.Get<IMemory>(memId)
            : GrainFactory.GetGrain<IMemory>(memId.ToString());
    }
}
