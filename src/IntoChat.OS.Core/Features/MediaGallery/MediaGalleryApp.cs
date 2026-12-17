/*
# Gallery
Role: Default
Shipped: true
Operations: open, filter, search, select

Consumer Media & Creations Gallery (app.media) indexing photos, vectors, UI designs, videos, audio,
3D scenes, CAD models, and AI/Space creations across workspace files with 1-click handoff to standalone
ArtCraft studio windows (PhotoCraft, VectorCraft, FilmCraft, SolidCraft).
*/
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.MediaGallery;

[Neuron("app.media"), OwnerSurface]
[Screen("app.media", Title = "Gallery", Icon = "image", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class MediaGalleryApp : AggregateScreen<MediaGalleryState>, INavigatedTo<string>
{
    public const string AppName = "media";
    private readonly ILogger<MediaGalleryApp> _logger;

    [ActivatorUtilitiesConstructor]
    public MediaGalleryApp(ILogger<MediaGalleryApp> logger) => _logger = logger;

    public static AppBundle Bundle => AppBundle.FromScreen<MediaGalleryApp>(
        AppName,
        "1.0.0",
        description: "Consumer Media & Creations Gallery for photos, vectors, videos, 3D scenes, and AI/Space media with 1-click ArtCraft studio editing.",
        operations:
        [
            new("open", "Open Gallery or focus a specific media asset path or category."),
            new("filter", "Filter Gallery items across All, Photos & Raster, Vectors & UI, Video & Audio, 3D & CAD, or AI & Space Media."),
            new("search", "Filter Gallery items by filename, format, or studio."),
            new("select", "Select a media item for lightbox preview and 1-click studio launch."),
        ]);

    public new MediaGalleryState State => base.State;
    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await RefreshFromWorkspaceAsync();
    }

    public async Task OnNavigatedTo(NavigationArrival<string> arrival, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var arg = arrival?.Args?.Trim();
        if (string.IsNullOrWhiteSpace(arg)) { return; }
        if (MediaGalleryCategories.IsValid(arg))
        {
            await ApplyDecisionAsync(State.SelectCategory(arg));
            return;
        }
        await Show(State with { SelectedPath = arg, Status = $"Inspecting {arg}." });
    }

    [On]
    public async Task Open(MediaGalleryOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RefreshFromWorkspaceAsync();
        var token = request.Category ?? request.Path ?? request.Input;
        if (!string.IsNullOrWhiteSpace(token))
        {
            if (MediaGalleryCategories.IsValid(token))
            {
                await ApplyDecisionAsync(State.SelectCategory(token));
            }
            else
            {
                await Show(State with { SelectedPath = token.Trim(), Status = $"Inspecting {token.Trim()}." });
            }
        }
    }

    [On]
    public Task Filter(MediaGalleryFilter request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SelectCategory(request.Category ?? string.Empty));
    }

    [On]
    public Task Search(MediaGallerySearch request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { SearchQuery = request.Value ?? string.Empty });
    }

    [On]
    public Task Select(MediaGallerySelect request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { SelectedPath = string.IsNullOrWhiteSpace(request.Path) ? null : request.Path.Trim() });
    }

    protected override Node Render(MediaGalleryState state)
    {
        var query = (state.SearchQuery ?? string.Empty).Trim();
        var visible = state.Items
            .Where(item => (state.ActiveCategory == MediaGalleryCategories.All || item.Category == state.ActiveCategory)
                && (query.Length == 0
                    || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || item.StudioTitle.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        var filterButtons = MediaGalleryCategories.Ordered
            .Select(cat => (state.ActiveCategory == cat ? PrimaryButton(cat) : GhostButton(cat))
                .Key($"media-cat-{SlugKey(cat)}")
                .Small()
                .Sends(new MediaGalleryFilter(cat))
                .ToNode())
            .ToArray();

        Node stage = visible.Length == 0
            ? Empty("No media creations yet", "Save or import photos, SVGs, videos, or 3D .glb scenes into your workspace to browse them here.")
            : Grid(3, Space.Sm, [
                .. visible.Select(item => (Node)new DigitalBrain.UI.Card(
                    item.Name,
                    $"{item.Category} · {item.Provenance}",
                    new List<Node>(),
                    Footer: PrimaryButton($"Edit in {item.StudioTitle}", "external-link")
                        .Key($"edit-{SlugKey(item.Path)}")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp(item.StudioId, item.Path).Arg)
                        .ToNode())
                {
                    Style = OsMixStyles.Card().Build(),
                }),
            ]);

        var page = WorkbenchPage(
            key: "media-gallery-page",
            title: "Gallery",
            subtitle: "Photos, vectors, videos, 3D models, and Space creations across your Brain.",
            toolbar: VStack(
                Space.Sm,
                OverflowSafeActionRow(filterButtons, maxVisible: 6, automationName: "Gallery category filters"),
                SearchField("Search media, formats, or studios…").Key("media-search").NoLabel().Value(state.SearchQuery).SendsOnChange(new MediaGallerySearch()).ToNode()).ToNode(),
            stage: stage);

        return AppShell("media-gallery-shell", sidebar: null, body: page, toolbar: null, inspector: null, automationName: "Gallery", paneToggles: false);
    }

    private async Task RefreshFromWorkspaceAsync()
    {
        if (GetOptional<IWorkspaceFiles>(WorkspaceFilesDefaults.Key, _logger) is not { } files) { return; }
        try
        {
            var entries = await files.List(string.Empty);
            var assets = new List<MediaGalleryAssetEntry>();
            foreach (var file in entries.Where(static f => !f.IsFolder))
            {
                if (MediaGalleryCategories.ClassifyFile(file.Path) is { } info)
                {
                    var provenance = info.Category == MediaGalleryCategories.AiSpaceMedia ? "AI & Space Media" : "Workspace Creation";
                    assets.Add(new MediaGalleryAssetEntry(file.Path, file.Name, info.Category, info.StudioId, info.StudioTitle, provenance));
                }
            }
            await Show(State with { Items = [.. assets] });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Workspace files optional while activating MediaGalleryApp.");
        }
    }

    private static string SlugKey(string raw)
    {
        Span<char> buf = stackalloc char[Math.Min(48, raw.Length)];
        var len = 0;
        foreach (var ch in raw)
        {
            if (len >= buf.Length) { break; }
            if (char.IsLetterOrDigit(ch)) { buf[len++] = char.ToLowerInvariant(ch); }
            else if (len > 0 && buf[len - 1] != '-') { buf[len++] = '-'; }
        }
        return len == 0 ? "item" : new string(buf[..len]).TrimEnd('-');
    }
}
