using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Gallery;

internal static class GalleryControlPages
{
    internal static IEnumerable<Node> RenderControlPage(GalleryPage page, GalleryState state) => page.Id switch
    {
        "control.button" => [RenderButtonShowcase()],
        "checkBox" or "control.checkBox" => [new CheckBox("checkBox", "Remember me", state.ControlledOn, Sends(new GalleryToggle()))],
        "toggleSwitch" => RenderToggleShowcase(state),
        "expander" => [new Card("Details", "Shown while expanded.", [new Text("Shown while expanded.")])],
        "tabStrip" => [new Tabs("tabStrip", "home", [new("home", "Home", Icon: "home"), new("files", "Files", Icon: "folder", Badge: "12"), new("share", "Share", Icon: "share-2")], Sends(new GalleryShowcaseCommand("tabs")))],
        "comboBox" => [new Select("comboBox", "Theme", "light", [new("light", "Light", Subtitle: "Warm daylight paper surface"), new("dark", "Dark", Subtitle: "High-contrast warm dark ink"), new("auto", "Auto", Subtitle: "Follow OS appearance schedule")], Sends(new GallerySelectModel()))],
        "listBox" => [new Collection([new("ana", "Ana", "Design Lead · PhotoCraft"), new("ben", "Ben", "Distributed Systems · .NET Aspire"), new("cy", "Cy", "Skill Authoring")])],
        "form" => [VStack(Space.Sm, [Field("Name", FieldKind.Text, "Your name", "name"), Field("Age", FieldKind.Number, key: "age"), Field("Bio", FieldKind.Multiline, key: "bio"), Field("API key", FieldKind.Secret, "Stored in your vault; only its reference is sent", GalleryPages.SecretField), Kit.Button("Save", new GalleryShowcaseCommand("form"), ButtonVariant.Primary, key: "form-save")])],
        "liveChart" or GalleryPages.LiveChart => [RenderChart(state)],
        "queryTable" or GalleryPages.TableQuery => [RenderTable(page.Id)],
        "kanban" => [new KanbanBoard("kanban", GalleryPages.Columns, state.Cards, Sends(new GalleryMoveCard()))],
        "stepper" => [VStack(Space.Xs, [StatusPill(StatusKind.Done, "Plan"), StatusPill(StatusKind.Working, "Build · Compiling"), StatusPill(StatusKind.Idle, "Ship")])],
        "tree" => [new JsonTree("Files", "{\"src\":[\"app.cs\"],\"docs\":[\"guide.md\"],\"README.md\":true}")],
        "slider" or "control.slider" => [new Slider("slider", "Volume", 50, 0, 100, Sends(new GalleryShowcaseCommand("slider")), Step: 5)],
        "searchBox" => [Field("Search", FieldKind.Search, "Filter skills, apps, or neurons…", "searchBox").SendsOnChange(new GalleryFilter())],
        "canvas" => [new DiagramCanvas("canvas", 1, [new("node-1", CanvasShape.Rect, "BrainHost", 40, 40)], [])],
        "chatThread" or GalleryPages.Message or GalleryPages.FailedReply or GalleryPages.CardInChat or GalleryPages.ActivityRow or GalleryPages.Composer or GalleryPages.Empty or GalleryPages.Waiting
            => RenderChatScenario(page.Id, state),
        _ => [new Text($"The {page.Id} control has no page yet.")],
    };

    private static Node RenderButtonShowcase() => VStack(
        Space.Md,
        HStack(
            Space.Sm,
            Kit.Button("Send", new GalleryShowcaseCommand("button", "send"), ButtonVariant.Primary, icon: "send", key: "control.button").Shortcut("⌘↵"),
            Kit.Button("Secondary", new GalleryShowcaseCommand("button", "secondary"), ButtonVariant.Secondary, icon: "sparkles", key: "btn-secondary"),
            Kit.Button("Soft Accent", new GalleryShowcaseCommand("button", "soft"), ButtonVariant.Soft, icon: "layers", key: "btn-soft"),
            Kit.Button("Ghost", new GalleryShowcaseCommand("button", "ghost"), ButtonVariant.Ghost, icon: "wand-sparkles", key: "btn-ghost"),
            Kit.Button("Delete", new GalleryShowcaseCommand("button", "danger"), ButtonVariant.DangerSecondary, icon: "trash-2", key: "btn-danger"),
            Kit.Button("Purge", new GalleryShowcaseCommand("button", "purge"), ButtonVariant.DangerPrimary, icon: "flame", key: "btn-danger-solid")),
        HStack(
            Space.Sm,
            Kit.Button("Compact Sm (30px)", new GalleryShowcaseCommand("button", "sm"), ButtonVariant.Secondary, key: "btn-sm", small: true),
            Kit.Button("Standard Md (36px)", new GalleryShowcaseCommand("button", "md"), ButtonVariant.Secondary, key: "btn-md") with { Size = ControlSize.Md },
            Kit.Button("Hero Lg (40px)", new GalleryShowcaseCommand("button", "lg"), ButtonVariant.Primary, key: "btn-lg").Shortcut("⌘K") with { Size = ControlSize.Lg },
            Kit.Button("Syncing FigCraft", new GalleryShowcaseCommand("button", "loading"), ButtonVariant.Soft, key: "btn-loading") with { Loading = true },
            Kit.Button("Guarded", new GalleryShowcaseCommand("button", "disabled"), ButtonVariant.Secondary, key: "btn-disabled") with { Enabled = false, Tooltip = "Requires owner capability approval" }));

    private static IEnumerable<Node> RenderToggleShowcase(GalleryState state) =>
    [
        new Toggle("toggleSwitch", "Wi-Fi", true, Sends(new GalleryToggle())),
        new Toggle(GalleryPages.ControlledSwitch, "Controlled: the Gallery owns this value", state.ControlledOn, Sends(new GalleryToggle())),
        new Toggle("toggle-locked", "Vault Encryption (Locked by OS policy)", true, Sends(new GalleryToggle()), IsEnabled: false),
        new Text(state.ControlledOn ? "The Gallery stored: on" : "The Gallery stored: off"),
    ];

    private static IEnumerable<Node> RenderChatScenario(string pageId, GalleryState state)
    {
        var messages = GalleryPages.Seed(pageId);
        var modelLabel = GalleryPages.Models.First(model => model.Id == state.Model).Label;
        var composer = new ComposerNode(
            pageId,
            Sends(new GalleryShowcaseCommand("composer")),
            pageId == GalleryPages.Composer ? "Message the model" : "Write a message",
            Enabled: pageId != GalleryPages.Waiting,
            ActiveModelLabel: pageId == GalleryPages.Composer ? modelLabel : null);
        var conv = new Conversation(
            pageId,
            messages,
            composer,
            Status: pageId == GalleryPages.FailedReply ? "failed" : pageId == GalleryPages.Waiting ? "working" : "ready",
            Empty: pageId == GalleryPages.Empty ? new EmptyStateNode("Ask anything to start.") : null,
            AutomationName: pageId);
        return pageId == GalleryPages.Composer
            ? [new Select(GalleryPages.ModelPicker, "Model", state.Model, GalleryPages.Models, Sends(new GallerySelectModel())), conv]
            : [conv];
    }

    private static Node RenderTable(string key) => new PagedTable(
        key,
        GalleryPages.InlineColumns,
        [.. GalleryPages.InlineRows.Select(static r => r.Cells)],
        0,
        GalleryPages.InlineRows.Count,
        Sends(new GalleryShowcaseCommand("table")));

    private static Node RenderChart(GalleryState state)
    {
        var points = GalleryPages.ChartSeed
            .Concat(Enumerable.Range(1, state.Appended).Select(GalleryPages.Point))
            .Select(static p => new ChartPointNode(p.Label, p.Value))
            .ToArray();
        return new Column(
        [
            new Chart("line", "Live points", points),
            Kit.Button("Append point", new GalleryAppend(), ButtonVariant.Primary, icon: "plus", key: "append"),
        ]);
    }
}
