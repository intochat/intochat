using IntoChat.Access;
using IntoChat.Capabilities.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.MediaGallery;

[Neuron("app.media"), OwnerSurface]
[Screen("app.media", Title = "Gallery", Icon = "image", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class MediaGalleryApp : WorkbenchScreenBase<MediaGalleryState>
{
    public const string AppName = "media";
    private readonly ILogger<MediaGalleryApp> _logger;
    private readonly IStorageMounts? _mounts;

    [ActivatorUtilitiesConstructor]
    public MediaGalleryApp(ILogger<MediaGalleryApp> logger, IStorageMounts? mounts = null)
    {
        _logger = logger;
        _mounts = mounts;
    }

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

    [On]
    public async Task Open(MediaGalleryOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RefreshFromWorkspaceAsync();
        await ApplyTokenAsync(request.Category ?? request.Path ?? request.Input);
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

    protected override Node RenderNode(MediaGalleryState state)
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
                .. visible.Select(item => (Node)new Card(
                    item.Name,
                    $"{item.Category} · {item.Provenance}",
                    new List<Node>(),
                    Footer: PrimaryButton($"Edit in {item.StudioTitle}", "external-link")
                        .Key($"edit-{SlugKey(item.Path)}")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp(item.StudioId, item.Path).Arg)
                        .ToNode())
                {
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

    private Task ApplyTokenAsync(string? rawToken)
    {
        var token = rawToken?.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return Task.CompletedTask;
        }

        return MediaGalleryCategories.IsValid(token)
            ? ApplyDecisionAsync(State.SelectCategory(token))
            : Show(State with { SelectedPath = token, Status = $"Inspecting {token}." });
    }

    private async Task RefreshFromWorkspaceAsync()
    {
        if (_mounts is null) { return; }
        try
        {
            if (await _mounts.TryGetWorkspaceAsync(Id.Brain) is not { } storage) { return; }
            var roots = await storage.Roots();
            if (roots.Count == 0) { return; }
            var page = await storage.List(roots[0].Id, new ListQuery(PageSize: 500));
            var assets = new List<MediaGalleryAssetEntry>();
            foreach (var file in page.Items.Where(static i => i.Kind == ItemKind.File))
            {
                var path = "/work/" + file.Name;
                if (MediaGalleryCategories.ClassifyFile(path) is { } info)
                {
                    var provenance = info.Category == MediaGalleryCategories.AiSpaceMedia ? "AI & Space Media" : "Workspace Creation";
                    assets.Add(new MediaGalleryAssetEntry(path, file.Name, info.Category, info.StudioId, info.StudioTitle, provenance));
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
