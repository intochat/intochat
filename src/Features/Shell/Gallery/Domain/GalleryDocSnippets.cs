namespace IntoChat.OS.Apps.Gallery;

internal static class GalleryDocSnippets
{
    public static string CSharpSnippetOf(GalleryPage page) => page.Id switch
    {
        "control.button" => """
            var ui = this.Controls();
            ui.Button("deploy", "Deploy Skill", icon: "zap", tone: "primary",
                onClick: Sends(new DeploySkill(skillId)));
            """,
        "checkBox" => """
            var ui = this.Controls();
            ui.CheckBox("terms", "Require owner capability approval",
                isOn: state.RequireApproval,
                onChange: Sends(new SetRequireApproval()));
            """,
        "toggleSwitch" => """
            var ui = this.Controls();
            ui.Toggle("wifi", "Wi-Fi", onContent: "On", offContent: "Off");
            ui.Toggle("dark-mode", "Dark Mode", isOn: state.DarkMode,
                onChange: Sends(new SetDarkMode()));
            """,
        "expander" => """
            var ui = this.Controls();
            ui.Expander("advanced", "Advanced token overrides", [
                Text("Revealed inside the collapsible disclosure body.")
            ]);
            """,
        "tabStrip" => """
            var ui = this.Controls();
            ui.Tabs("view-tabs", [
                new("all", "All", Icon: "layers"),
                new("skills", "Skills", Icon: "sparkles", Badge: "3"),
                new("apps", "Apps", Icon: "layout-grid", Badge: "15"),
            ], selectedId: state.Tab, onSelect: Sends(new SelectTab()));
            """,
        "comboBox" => """
            var ui = this.Controls();
            ui.Select("studio-picker", "Active Studio", [
                new("figcraft", "FigCraft", Subtitle: "UI & Design System Studio"),
                new("vectorcraft", "VectorCraft", Subtitle: "Keylined Icon & SVG Studio"),
            ], selectedId: state.StudioId, onSelect: Sends(new SwitchStudio()));
            """,
        "listBox" => """
            var ui = this.Controls();
            ui.ListView("catalog", [
                new("figcraft", "FigCraft", "UI Kit & Variable Studio",
                    Group: "Creative Studio", Icon: "artcraft:figcraft", Badge: "Synced", BadgeTone: "done"),
                new("aspire", ".NET Aspire", "Distributed app orchestrator",
                    Group: "Developer", Icon: "brand:aspire", Badge: "Installed", BadgeTone: "accent"),
            ], selectedId: state.SelectedId, showAppIcons: true, onSelect: Sends(new SelectCatalogItem()));
            """,
        "searchBox" => """
            var ui = this.Controls();
            ui.SearchBox("search", "Search controls, templates, or neurons…",
                value: state.SearchQuery,
                onSearch: Sends(new FilterCatalog()));
            """,
        "form" => """
            var ui = this.Controls();
            ui.Form("api-key-form", [
                new("provider", "Provider", Placeholder: "Anthropic"),
                new("apiKey", "API Key", FormFieldKind.Secret, Placeholder: "Sealed in vault as secret://…"),
            ], submitLabel: "Connect Provider", onSubmit: Sends(new SaveProviderConnection()));
            """,
        "slider" => """
            var ui = this.Controls();
            ui.Slider("opacity", "Window Opacity", min: 50, max: 100, step: 5, unit: "%", value: state.Opacity);
            """,
        "liveChart" or GalleryPages.LiveChart => """
            var ui = this.Controls();
            ui.LiveChart("telemetry", "Turn Throughput", kind: "bar");
            """,
        "queryTable" or GalleryPages.TableQuery => """
            var ui = this.Controls();
            ui.QueryTable("tasks", "Release Tasks",
                columns: [new("task", "Task"), new("owner", "Owner"), new("stage", "Stage")],
                rows: [new("ship", ["Ship UI Kit 2.0", "Ada", "Doing"])]);
            """,
        "kanban" => """
            var ui = this.Controls();
            ui.Kanban("board", "Release", columns, state.Cards);
            """,
        "stepper" => """
            var ui = this.Controls();
            ui.Stepper("release-steps", [
                new("design", "FigCraft Tokens", StepperStatus.Done),
                new("kit", "Build C# UI Kit", StepperStatus.Active, "Verifying"),
                new("ship", "Publish Theme", StepperStatus.Pending),
            ], title: "Release Pipeline");
            """,
        "tree" => """
            var ui = this.Controls();
            ui.Tree("files", [
                new("design", "design", IsFolder: true),
                new("kit", "intochat-ui-kit.figcraft", ParentId: "design", Icon: "pen-tool"),
            ]);
            """,
        "canvas" => """
            var ui = this.Controls();
            ui.Canvas("arch", title: "System Architecture", document: "/work/architecture.markdraw");
            """,
        "codeDiff" => """
            var ui = this.Controls();
            ui.CodeDiff("review", title: "UI Kit Materiality Review", splitMode: true);
            """,
        "chatThread" or _ when page.Group == GalleryPages.Scenario => """
            var ui = this.Controls();
            ui.ChatThread("assistant", placeholder: "Ask @ino to design or theme…",
                title: "@ino", presence: "Ready", avatarKind: "agent");
            """,
        "masterDetail" => """
            MasterDetail(
                key: "marketplace-window",
                title: "Marketplace",
                subtitle: "Verified skills and workspace apps.",
                master: VStack(Space.Sm)[
                    ui.SearchBox("search", "Search…", state.Query, onSearch: Sends(new SearchCatalog())),
                    ui.ListView("items", items, state.SelectedId, showAppIcons: true, onSelect: Sends(new SelectItem())),
                ],
                detail: RenderSelectedDetail(state));
            """,
        "workbenchPage" => """
            WorkbenchPage(
                key: "creator-workbench",
                title: "UI Kit Studio",
                subtitle: "Deterministic 100%-height stage with top toolbar",
                toolbar: ui.Tabs("files", tabs, state.ActiveTab, onSelect: Sends(new SelectTab())),
                stage: CodeBlock("Kit.cs", sourceCode, "csharp"));
            """,
        _ => GalleryDocCatalog.ComponentsByCatalogKind.TryGetValue(page.Id, out var bindings)
            ? $"""
            using static IntoChat.OS.UI.Kit;

            {string.Join("\n\n", bindings.Select(static b => $"FigCraft '{b.Component}' -> Flutter `{b.FlutterSymbol}`:\n{b.CSharpSnippet}"))}
            """
            : $$"""
            using static IntoChat.OS.UI.Kit;

            Card("{{GalleryDocCatalog.DisplayTitleOf(page)}}")[
            ];
            """,
    };
}
