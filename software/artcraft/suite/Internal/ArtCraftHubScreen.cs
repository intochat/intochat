using System.Text.Json;
using System.Text.Json.Serialization;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace ArtCraft.Software.Suite.Internal;

[GenerateSerializer, Alias("artcraft.hub-recent-file")]
internal sealed record ArtCraftRecentFileRecord(
    [property: Id(0)] string Id,
    [property: Id(1)] string FileName,
    [property: Id(2)] string FilePath,
    [property: Id(3)] string StudioId,
    [property: Id(4)] string StudioTitle,
    [property: Id(5)] string StatusLabel);

[GenerateSerializer, Alias("artcraft.hub-state")]
internal sealed record ArtCraftHubState(
    [property: Id(0)] string Tab = "all",
    [property: Id(1)] string SearchQuery = "",
    [property: Id(2)] ArtCraftRecentFileRecord[]? RecentFiles = null,
    [property: Id(3)] string? StatusBanner = null)
{
    public ArtCraftHubState() : this("all", "", [], null) { }
}

[Signal("artcraft.open")]
public sealed record ArtCraftHubOpen(string? Tab = null) : Signal;

[Signal("artcraft.set-tab")]
public sealed record ArtCraftSetTab(string? Value = null, string? Tab = null) : Signal;

[Signal("artcraft.search")]
public sealed record ArtCraftSearch(string? Value = null) : Signal;

[Signal("artcraft.record-recent")]
public sealed record ArtCraftRecordRecentFile(string StudioId, string FilePath, string StatusLabel = "Saved via craft-web-host") : Signal;

[Signal("artcraft.launch")]
public sealed record ArtCraftLaunchStudio(string StudioId, string? FilePath = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ArtCraftHubState))]
[JsonSerializable(typeof(ArtCraftRecentFileRecord))]
internal sealed partial class ArtCraftHubJsonContext : JsonSerializerContext;

[GrainType("app.artcraft")]
[OwnerSurface]
[Screen("app.artcraft", Title = "ArtCraft", Icon = "layers", Category = "Creative", Dock = 6)]
internal sealed class ArtCraftHubScreen(
    [PersistentState("artcraft-hub", "brain-state")] IPersistentState<ArtCraftHubState> state)
    : Screen<ArtCraftHubState>(state), IArtCraftHubScreen
{
    private static readonly string[] FeaturedStudioOrder =
    [
        "figcraft", "gridcraft", "wordcraft", "deckcraft", "vectorcraft",
        "filmcraft", "soundcraft", "pdfcraft", "cadcraft", "lightcraft",
        "photocraft", "effectcraft", "designcraft", "texturecraft", "materialcraft",
        "solidcraft", "sculta",
    ];

    private static readonly ArtCraftRecentFileRecord[] DefaultRecentFiles =
    [
        new("recent:ui-kit", "IntoChat OS UI Kit.figcraft", @"E:\intochat\design\IntoChat OS UI Kit.figcraft", "figcraft", "FigCraft", "Saved via craft-web-host"),
        new("recent:book1", "Book1.xlsx", @"C:\Users\Owner\Downloads\Book1.xlsx", "gridcraft", "GridCraft", "Synced · Formula live"),
        new("recent:vision", "Product_Vision_2027.docx", @"E:\intochat\RND\Product_Vision_2027.docx", "wordcraft", "WordCraft", "Saved 1h ago"),
        new("recent:deck", "Investor_Deck.deckcraft", @"E:\intochat\design\Investor_Deck.deckcraft", "deckcraft", "DeckCraft", "Synced · Mesh"),
    ];

    static ArtCraftHubScreen()
    {
        RuntimeProtocol.Register(ArtCraftHubJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<ArtCraftHubScreen>(
        "artcraft",
        "1.6.0",
        description: "ArtCraft Creative Suite Hub with all 17 WASM studios and craft-web-host Direct Ctrl+S recent files.",
        operations:
        [
            new("open", "Open ArtCraft Hub on All Apps or Recent Files."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (State.RecentFiles is not { Length: > 0 })
        {
            await Show(State with { RecentFiles = DefaultRecentFiles });
        }
    }

    protected override View Render(ArtCraftHubState s)
    {
        var tab = NormalizeTab(s.Tab);
        var header = Ui.HStack(
            Space.Sm,
            Ui.TextBox(
                "textbox:artcraft-search",
                "Search",
                new ArtCraftSearch(),
                kind: TextBoxKind.Search,
                value: s.SearchQuery,
                placeholder: "Search 17 ArtCraft studios or recent files...",
                liveChange: true),
            Ui.Tabs(
                "tabs:artcraft",
                tab,
                [new("all", "All Apps (17)"), new("recent", "Recent Files")],
                new ArtCraftSetTab()),
            Ui.StatusPill(StatusKind.Done, "craft-web-host · Direct Ctrl+S"));

        var rootNodes = new List<Node>
        {
            Ui.Heading("ArtCraft Creative Suite", 2, "17 WASM studios with craft-web-host Direct Ctrl+S disk save & FastCDC rollback."),
            header,
        };

        if (s.StatusBanner is { Length: > 0 } banner)
        {
            rootNodes.Add(Ui.Banner("banner:artcraft-status", banner, tone: "info"));
        }

        rootNodes.Add(tab == "recent" ? RenderRecentFiles(s) : RenderStudioGrid(s));
        return new View("ArtCraft", Ui.VStack(Space.Md, [.. rootNodes]));
    }

    private static Node RenderStudioGrid(ArtCraftHubState s)
    {
        var query = (s.SearchQuery ?? string.Empty).Trim();
        var ordered = FeaturedStudioOrder
            .Select(ArtCraftCatalog.Find)
            .Where(static d => d is not null)
            .Cast<ArtCraftStudioDescriptor>()
            .Where(d => query.Length == 0
                || d.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || d.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                || d.SupportedExtensions.Any(e => e.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        if (ordered.Length == 0)
        {
            return Ui.Panel(
                "panel:artcraft-no-matches",
                title: "No matching ArtCraft studios",
                subtitle: "Clear your search filter to browse all 17 WASM studios.",
                surface: SurfaceKind.Recessed,
                children: [Ui.Button("btn:clear-artcraft-search", "Clear Search", new ArtCraftSearch(""), ButtonVariant.Secondary, small: true)]);
        }

        var cards = new List<Node>(ordered.Length);
        foreach (var d in ordered)
        {
            cards.Add(Ui.Panel(
                key: $"studio:{d.Id}",
                surface: SurfaceKind.Elevated,
                padding: 14,
                children:
                [
                    Ui.HStack(
                        Space.Sm,
                        Ui.BrandIcon($"brand:{d.Id}", ResolveBrandAsset(d.Id), size: 36, isAppTile: false),
                        Ui.Heading(d.Title, 3, d.Subtitle)),
                    Ui.HStack(
                        Space.Xs,
                        Ui.Badge(string.Join(" ", d.SupportedExtensions.Take(2)), tone: "neutral"),
                        Ui.Button($"btn:launch:{d.Id}", "Launch", new Intent(IntentKind.OpenWindow, d.Id), ButtonVariant.Secondary, icon: "external-link", small: true)),
                ]));
        }

        return Ui.Grid(columns: 4, gap: 14, children: [.. cards]);
    }

    private static Node RenderRecentFiles(ArtCraftHubState s)
    {
        var query = (s.SearchQuery ?? string.Empty).Trim();
        var files = (s.RecentFiles is { Length: > 0 } stored ? stored : DefaultRecentFiles)
            .Where(f => query.Length == 0
                || f.FileName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || f.StudioTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                || f.FilePath.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(16)
            .ToArray();

        if (files.Length == 0)
        {
            return Ui.Panel(
                "panel:recent-no-matches",
                title: "No matching recent files",
                subtitle: "Clear your search filter or open a file from Files Explorer.",
                surface: SurfaceKind.Recessed,
                children: [Ui.Button("btn:clear-recent-search", "Clear Search", new ArtCraftSearch(""), ButtonVariant.Secondary, small: true)]);
        }

        var rows = new List<Node>(files.Length);
        foreach (var r in files)
        {
            var target = $"{r.StudioId}?doc={Uri.EscapeDataString(r.FilePath)}";
            rows.Add(Ui.Panel(
                key: $"recent:{r.Id}",
                surface: SurfaceKind.Elevated,
                padding: 12,
                children:
                [
                    Ui.HStack(
                        Space.Sm,
                        Ui.BrandIcon($"recent-icon:{r.Id}", ResolveBrandAsset(r.StudioId), size: 30, isAppTile: false),
                        Ui.Heading(r.FileName, 3, r.FilePath),
                        Ui.Badge(r.StudioTitle, tone: "accent"),
                        Ui.StatusPill(StatusKind.Done, r.StatusLabel),
                        Ui.Button($"btn:reopen:{r.Id}", $"Open in {r.StudioTitle}", new Intent(IntentKind.OpenWindow, target), ButtonVariant.Primary, icon: "external-link", small: true)),
                ]));
        }

        return Ui.VStack(Space.Sm, [.. rows]);
    }

    [On]
    public Task On(ArtCraftHubOpen msg)
    {
        var tab = NormalizeTab(msg.Tab ?? State.Tab);
        var recent = State.RecentFiles is { Length: > 0 } stored ? stored : DefaultRecentFiles;
        return Show(State with { Tab = tab, RecentFiles = recent });
    }

    [On]
    public Task On(ArtCraftSetTab msg)
        => Show(State with { Tab = NormalizeTab(msg.Value ?? msg.Tab) });

    [On]
    public Task On(ArtCraftSearch msg)
        => Show(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });

    public Task RecordRecentFileAsync(string studioId, string filePath, string statusLabel = "Saved via craft-web-host")
        => On(new ArtCraftRecordRecentFile(studioId, filePath, statusLabel));

    [On]
    public Task On(ArtCraftRecordRecentFile msg)
    {
        var studioId = (msg.StudioId ?? "figcraft").Trim().ToLowerInvariant();
        var descriptor = ArtCraftCatalog.Find(studioId);
        var studioTitle = descriptor?.Title ?? studioId;
        var fileName = Path.GetFileName(msg.FilePath.Trim());
        if (string.IsNullOrWhiteSpace(fileName)) { fileName = msg.FilePath.Trim(); }
        var id = $"recent:{studioId}:{fileName.ToLowerInvariant()}";
        var record = new ArtCraftRecentFileRecord(id, fileName, msg.FilePath.Trim(), studioId, studioTitle, msg.StatusLabel);
        var existing = State.RecentFiles is { Length: > 0 } stored ? stored : DefaultRecentFiles;
        var next = new[] { record }
            .Concat(existing.Where(x => !string.Equals(x.FilePath, record.FilePath, StringComparison.OrdinalIgnoreCase)))
            .Take(16)
            .ToArray();
        return Show(State with { RecentFiles = next });
    }

    [On]
    public Task On(ArtCraftLaunchStudio msg)
    {
        var studioId = (msg.StudioId ?? "figcraft").Trim().ToLowerInvariant();
        IntoChatTelemetry.ArtCraftOpens.Add(1, new KeyValuePair<string, object?>("studio", studioId));
        return Show(State with { StatusBanner = $"Launched {studioId}." });
    }

    private static string ResolveBrandAsset(string studioId)
        => string.Equals(studioId, "sculta", StringComparison.OrdinalIgnoreCase)
            ? "assets/brands/artcraft/solidcraft.png"
            : $"assets/brands/artcraft/{studioId.Trim().ToLowerInvariant()}.png";

    private static string NormalizeTab(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "recent" or "files" => "recent",
        _ => "all",
    };
}
