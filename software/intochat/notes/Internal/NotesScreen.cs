using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Notes.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Notes.Internal;

[GenerateSerializer, Alias("notes.notebook-tab")]
internal sealed record NotesNotebookTab(
    [property: Id(0)] string Id,
    [property: Id(1)] string Label,
    [property: Id(2)] string ColorHex);

[GenerateSerializer, Alias("notes.page-entry")]
internal sealed record NotesPageEntry(
    [property: Id(0)] string Id,
    [property: Id(1)] string NotebookId,
    [property: Id(2)] string GroupName,
    [property: Id(3)] string Title,
    [property: Id(4)] string Markdown,
    [property: Id(5)] string? VoiceClipDuration = null,
    [property: Id(6)] string? VoiceTranscript = null);

[GenerateSerializer, Alias("notes.screen-state")]
internal sealed record NotesScreenState(
    [property: Id(0)] string ActiveNotebookId = "arch",
    [property: Id(1)] string ActivePageId = "page:ring0-custody",
    [property: Id(2)] string SearchQuery = "",
    [property: Id(3)] bool SlashMenuOpen = false,
    [property: Id(4)] NotesNotebookTab[]? Notebooks = null,
    [property: Id(5)] NotesPageEntry[]? Pages = null,
    [property: Id(6)] string? StatusBanner = null)
{
    public NotesScreenState() : this("arch", "page:ring0-custody", "", false, null, null, null) { }
}

[Signal("notes.open")]
public sealed record NotesOpen(string? NotebookId = null) : Signal;

[Signal("notes.ui.select-notebook")]
public sealed record NotesSelectNotebook(string? Value = null) : Signal;

[Signal("notes.ui.rename-notebook")]
public sealed record NotesRenameNotebook(string? Value = null, string? NotebookId = null) : Signal;

[Signal("notes.ui.search")]
public sealed record NotesSearch(string? Value = null) : Signal;

[Signal("notes.ui.select-page")]
public sealed record NotesSelectPage(string? Value = null) : Signal;

[Signal("notes.ui.create-page")]
public sealed record NotesCreatePage(string? Title = null) : Signal;

[Signal("notes.ui.update-title")]
public sealed record NotesUpdateTitle(string? Value = null) : Signal;

[Signal("notes.ui.update-body")]
public sealed record NotesUpdateBody(string? Value = null) : Signal;

[Signal("notes.ui.save-page")]
public sealed record NotesSavePage : Signal;

[Signal("notes.ui.toggle-slash-menu")]
public sealed record NotesToggleSlashMenu : Signal;

[Signal("notes.ui.insert-slash-block")]
public sealed record NotesInsertSlashBlock(string BlockKind) : Signal;

[Signal("notes.ui.capture-voice")]
public sealed record NotesCaptureVoiceClip(int DurationSeconds = 24) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(NotesScreenState))]
[JsonSerializable(typeof(NotesNotebookTab))]
[JsonSerializable(typeof(NotesPageEntry))]
internal sealed partial class NotesScreenJsonContext : JsonSerializerContext;

[GrainType("app.notes")]
[OwnerSurface]
[Screen("app.notes", Title = "Notes", Icon = "file-text", Category = "Productivity", Dock = 7)]
internal sealed class NotesScreen(
    [PersistentState("notes-screen-v5", "brain-state")] IPersistentState<NotesScreenState> state)
    : Screen<NotesScreenState>(state), INotesScreen
{
    private static readonly NotesNotebookTab[] DefaultNotebooks =
    [
        new("arch", "Architecture", AccentToken.Primary),
        new("product", "Product Specs", AccentToken.Green),
        new("meetings", "Meeting Notes", AccentToken.Amber),
        new("research", "Research", AccentToken.Purple),
    ];

    private static readonly NotesPageEntry[] DefaultPages =
    [
        new(
            "page:ring0-custody",
            "arch",
            "Core OS",
            "Ring-0 Custody & Isolation",
            "# Ring-0 Custody\n\n- Zero Orleans or DB references in `IntoChat.OS`.\n- Every software package compiles as an independent `ISoftware`.\n- Type `/` to insert headings, checklists, code blocks, or ask Assistant to draft."),
        new(
            "page:synapses",
            "arch",
            "Core OS",
            "DigitalBrain Synapses",
            "# DigitalBrain Synapses\n\nStateless neurons route signals while native Orleans grains own durable state."),
        new(
            "page:ui-v5",
            "product",
            "UI v5 Specs",
            "Notes & Slash Commands",
            "# UI v5 Productivity Suite\n\nColored renameable notebook tabs with nested page groups and ambient voice indexing."),
        new(
            "page:q4-sync",
            "meetings",
            "Meeting Logs",
            "Q4 Architecture Review",
            "# Q4 Architecture Review\n\n- Verified Native AOT Kernel publish.\n- Approved 56-node UI v5 renderer.",
            VoiceClipDuration: "0:45 · Indexed to Memory",
            VoiceTranscript: "Discussed Q4 roadmap and agreed to ship UI v5 productivity suite."),
        new(
            "page:fastcdc",
            "research",
            "Storage",
            "FastCDC Rollback Shards",
            "# FastCDC Rollback\n\nContent-addressed SHA-256 shards guarantee lossless rollback on direct Ctrl+S saves."),
    ];

    static NotesScreen()
    {
        RuntimeProtocol.Register(NotesScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<NotesScreen>(
        "notes",
        "1.6.0",
        description: "UI v5 Notes with colored renameable notebook tabs, nested page groups, '/' slash menu, and >=20s voice-to-Memory indexing.",
        operations:
        [
            new("open", "Open Notes on the active notebook and page."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (State.Notebooks is not { Length: > 0 } || State.Pages is not { Length: > 0 })
        {
            await Show(State with { Notebooks = DefaultNotebooks, Pages = DefaultPages });
        }
    }

    protected override View Render(NotesScreenState s)
    {
        var notebooks = s.Notebooks is { Length: > 0 } nb ? nb : DefaultNotebooks;
        var pages = s.Pages is { Length: > 0 } pg ? pg : DefaultPages;
        var activeNotebook = notebooks.FirstOrDefault(n => string.Equals(n.Id, s.ActiveNotebookId, StringComparison.OrdinalIgnoreCase)) ?? notebooks[0];
        var notebookPages = pages
            .Where(p => string.Equals(p.NotebookId, activeNotebook.Id, StringComparison.OrdinalIgnoreCase))
            .Where(p => string.IsNullOrWhiteSpace(s.SearchQuery)
                || p.Title.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)
                || p.Markdown.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)
                || p.GroupName.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var activePage = pages.FirstOrDefault(p => string.Equals(p.Id, s.ActivePageId, StringComparison.OrdinalIgnoreCase))
            ?? notebookPages.FirstOrDefault()
            ?? pages[0];

        var tabItems = notebooks
            .Select(n => new ColoredTab(n.Id, n.Label, n.ColorHex, Selected: string.Equals(n.Id, activeNotebook.Id, StringComparison.OrdinalIgnoreCase), Renameable: true))
            .ToArray();

        var topBar = Layout.HStack(
            Space.Sm,
            new ColoredTabStrip("tabs:notebooks", tabItems, Sends(new NotesSelectNotebook()), Sends(new NotesRenameNotebook())),
            new InlineSave("inline:rename-notebook", "Rename Tab", activeNotebook.Label, "Notebook name...", Sends(new NotesRenameNotebook())),
            new Button("btn:new-note", "New Page", Command: Sends(new NotesCreatePage()), Icon: "plus", Variant: ButtonVariant.Primary));

        var treeItems = notebookPages
            .GroupBy(static p => p.GroupName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new TreeItemNode(
                Id: $"group:{g.Key.ToLowerInvariant().Replace(' ', '-')}",
                Label: g.Key,
                Icon: "folder",
                Expanded: true,
                Children:
                [
                    .. g.Select(p => new TreeItemNode(
                        Id: p.Id,
                        Label: p.Title,
                        Icon: "file-text")),
                ]))
            .ToArray();

        var leadingPane = Layout.VStack(
            Space.Sm,
            new TextBox(
                "textbox:notes-search",
                "Search",
                Kind: TextBoxKind.Search,
                Value: s.SearchQuery,
                Placeholder: "Filter pages...",
                LiveChange: true).Sends(new NotesSearch()),
            new TreeView("tree:note-pages", treeItems, SelectedId: activePage.Id, OnSelect: Sends(new NotesSelectPage())));

        var slashTrigger = new Button(
            "btn:toggle-slash-menu",
            "/ Slash Commands",
            Command: Sends(new NotesToggleSlashMenu()),
            Icon: "sparkles",
            Variant: s.SlashMenuOpen ? ButtonVariant.Primary : ButtonVariant.Secondary);

        var slashContent = Layout.VStack(
            Space.Xs,
            new Button("btn:slash:heading", "Heading", Command: Sends(new NotesInsertSlashBlock("heading")), Icon: "heading", Variant: ButtonVariant.Ghost),
            new Button("btn:slash:checklist", "Checklist", Command: Sends(new NotesInsertSlashBlock("checklist")), Icon: "check-square", Variant: ButtonVariant.Ghost),
            new Button("btn:slash:code", "Code", Command: Sends(new NotesInsertSlashBlock("code")), Icon: "code", Variant: ButtonVariant.Ghost),
            new Button("btn:slash:assistant-draft", "Ask Assistant to Draft", Command: Sends(new NotesInsertSlashBlock("assistant-draft")), Icon: "sparkles", Variant: ButtonVariant.Primary));

        var editorNodes = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new BreadcrumbBar(
                    "breadcrumb:notes",
                    [
                        new BreadcrumbItem(activeNotebook.Id, activeNotebook.Label),
                        new BreadcrumbItem("group", activePage.GroupName),
                        new BreadcrumbItem(activePage.Id, activePage.Title),
                    ]),
                new Badge("Editorial · WarmPaper", "neutral"),
                new Badge("Ask Ino", "accent")),
            new InlineSave("inline:note-title", "Page Title", activePage.Title, "Page title...", Sends(new NotesUpdateTitle())),
            Layout.HStack(
                Space.Sm,
                new Popover("popover:slash-menu", slashTrigger, slashContent, Open: s.SlashMenuOpen, OnDismiss: Sends(new NotesToggleSlashMenu())),
                new Button("btn:record-voice-note", "Voice Note (24s -> Memory)", Command: Sends(new NotesCaptureVoiceClip(24)), Icon: "mic", Variant: ButtonVariant.Secondary),
                new Button("btn:save-note", "Save Note", Command: Sends(new NotesSavePage()), Icon: "save", Variant: ButtonVariant.Primary)),
        };

        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            editorNodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        if (!string.IsNullOrWhiteSpace(activePage.VoiceClipDuration))
        {
            editorNodes.Add(new VoiceClipCard(
                $"voice:{activePage.Id}",
                activePage.Id,
                activePage.VoiceClipDuration,
                activePage.VoiceTranscript));
        }

        editorNodes.Add(new TextBox(
            "textbox:note-markdown",
            "Markdown",
            Kind: TextBoxKind.Multiline,
            Value: activePage.Markdown,
            Placeholder: "Write Markdown or type '/' for slash commands...",
            LiveChange: true).Sends(new NotesUpdateBody()));
        editorNodes.Add(new Panel("Preview", [new Markdown(activePage.Markdown)]));

        var split = new SplitPane(
            Leading: leadingPane,
            Trailing: Layout.VStack(Space.Sm, [.. editorNodes]),
            Ratio: 0.28,
            LeadingExtent: 264, ShellFrame: true);

        return new View("Notes", Layout.VStack(Space.Md, topBar, split));
    }

    [On]
    public Task On(NotesOpen msg)
    {
        var notebooks = State.Notebooks is { Length: > 0 } nb ? nb : DefaultNotebooks;
        var pages = State.Pages is { Length: > 0 } pg ? pg : DefaultPages;
        var nbId = string.IsNullOrWhiteSpace(msg.NotebookId) ? State.ActiveNotebookId : msg.NotebookId.Trim();
        return Show(State with { ActiveNotebookId = nbId, Notebooks = notebooks, Pages = pages });
    }

    [On]
    public Task On(NotesSelectNotebook msg)
    {
        var notebooks = State.Notebooks is { Length: > 0 } nb ? nb : DefaultNotebooks;
        var pages = State.Pages is { Length: > 0 } pg ? pg : DefaultPages;
        var target = notebooks.FirstOrDefault(n => string.Equals(n.Id, msg.Value, StringComparison.OrdinalIgnoreCase)) ?? notebooks[0];
        var firstPage = pages.FirstOrDefault(p => string.Equals(p.NotebookId, target.Id, StringComparison.OrdinalIgnoreCase))?.Id ?? State.ActivePageId;
        return Show(State with { ActiveNotebookId = target.Id, ActivePageId = firstPage, SlashMenuOpen = false, Notebooks = notebooks, Pages = pages });
    }

    [On]
    public Task On(NotesRenameNotebook msg)
    {
        var nextLabel = msg.Value?.Trim();
        if (string.IsNullOrWhiteSpace(nextLabel))
        {
            return Task.CompletedTask;
        }

        var notebooks = (State.Notebooks is { Length: > 0 } nb ? nb : DefaultNotebooks).ToArray();
        var targetId = string.IsNullOrWhiteSpace(msg.NotebookId) ? State.ActiveNotebookId : msg.NotebookId.Trim();
        for (var i = 0; i < notebooks.Length; i++)
        {
            if (string.Equals(notebooks[i].Id, targetId, StringComparison.OrdinalIgnoreCase))
            {
                notebooks[i] = notebooks[i] with { Label = nextLabel };
            }
        }

        return Show(State with { Notebooks = notebooks, StatusBanner = $"Renamed notebook to {nextLabel}." });
    }

    [On]
    public Task On(NotesSearch msg)
        => ShowEphemeral(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });

    [On]
    public Task On(NotesSelectPage msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Value) || msg.Value.StartsWith("group:", StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        return Show(State with { ActivePageId = msg.Value.Trim(), SlashMenuOpen = false });
    }

    [On]
    public Task On(NotesCreatePage msg)
    {
        var pages = (State.Pages is { Length: > 0 } pg ? pg : DefaultPages).ToList();
        var id = $"page:{Guid.NewGuid():N}";
        var title = string.IsNullOrWhiteSpace(msg.Title) ? $"Untitled Note {pages.Count + 1}" : msg.Title.Trim();
        pages.Insert(0, new NotesPageEntry(id, State.ActiveNotebookId, "Quick Notes", title, $"# {title}\n\n"));
        IntoChatTelemetry.NotesSaved.Add(1, new KeyValuePair<string, object?>("source", "notes-screen"));
        return Show(State with { ActivePageId = id, Pages = [.. pages], StatusBanner = $"Created '{title}'." });
    }

    [On]
    public Task On(NotesUpdateTitle msg)
    {
        var title = msg.Value?.Trim();
        if (string.IsNullOrWhiteSpace(title)) { return Task.CompletedTask; }
        var pages = UpdateActivePage(p => p with { Title = title });
        IntoChatTelemetry.NotesSaved.Add(1, new KeyValuePair<string, object?>("source", "notes-screen"));
        return Show(State with { Pages = pages, StatusBanner = $"Saved '{title}'." });
    }

    [On]
    public Task On(NotesUpdateBody msg)
    {
        var body = msg.Value ?? string.Empty;
        var openSlash = body.EndsWith("/", StringComparison.Ordinal);
        var pages = UpdateActivePage(p => p with { Markdown = body });
        return Show(State with { Pages = pages, SlashMenuOpen = openSlash || State.SlashMenuOpen });
    }

    [On]
    public Task On(NotesSavePage _)
    {
        IntoChatTelemetry.NotesSaved.Add(1, new KeyValuePair<string, object?>("source", "notes-screen"));
        return Show(State with { StatusBanner = "Saved note to local workspace." });
    }

    [On]
    public Task On(NotesToggleSlashMenu _)
        => Show(State with { SlashMenuOpen = !State.SlashMenuOpen });

    [On]
    public Task On(NotesInsertSlashBlock msg)
    {
        var snippet = (msg.BlockKind ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "heading" => "\n\n## Section Heading\n",
            "checklist" => "\n\n- [ ] Action item\n",
            "code" => "\n\n```csharp\n// IntoChat OS snippet\n```\n",
            "assistant-draft" => "\n\n> Assistant Draft: Synthesized key architectural takeaways and next steps.\n",
            _ => "\n",
        };
        var pages = UpdateActivePage(p => p with { Markdown = p.Markdown + snippet });
        IntoChatTelemetry.NotesSaved.Add(1, new KeyValuePair<string, object?>("source", "slash-command"));
        return Show(State with { Pages = pages, SlashMenuOpen = false, StatusBanner = $"Inserted {msg.BlockKind} block." });
    }

    [On]
    public Task On(NotesCaptureVoiceClip msg)
    {
        var indexed = msg.DurationSeconds >= 20;
        var label = indexed ? $"0:{msg.DurationSeconds:D2} · Indexed to Memory" : $"0:{msg.DurationSeconds:D2} · Ephemeral Dictation";
        var transcript = indexed
            ? "Captured meeting decisions and automatically indexed episode to Brain Memory."
            : "Short voice dictation transcribed without polluting Memory.";
        var pages = UpdateActivePage(p => p with { VoiceClipDuration = label, VoiceTranscript = transcript });
        if (indexed)
        {
            IntoChatTelemetry.NotesSaved.Add(1, new KeyValuePair<string, object?>("source", "voice-memory"));
        }

        return Show(State with { Pages = pages, StatusBanner = indexed ? "Voice note indexed to Memory." : "Dictation captured." });
    }

    private NotesPageEntry[] UpdateActivePage(Func<NotesPageEntry, NotesPageEntry> update)
    {
        var pages = (State.Pages is { Length: > 0 } pg ? pg : DefaultPages).ToArray();
        for (var i = 0; i < pages.Length; i++)
        {
            if (string.Equals(pages[i].Id, State.ActivePageId, StringComparison.OrdinalIgnoreCase))
            {
                pages[i] = update(pages[i]);
                break;
            }
        }

        return pages;
    }
}
