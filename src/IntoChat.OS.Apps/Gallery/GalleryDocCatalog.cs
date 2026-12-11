using DigitalBrain.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Gallery;

/// <summary>
/// WinUI 3 Gallery-grade interactive documentation metadata: Lucide icons, control descriptions,
/// and copyable C# <c>Screen.Controls()</c> / <c>Child&lt;I*Control, *Props&gt;</c> SDK snippets.
/// </summary>
internal static class GalleryDocCatalog
{
    public static string IconOf(GalleryPage page) => page.Id switch
    {
        "control.button" or "button" or "buttonControlView" => "mouse-pointer-click",
        "iconButton" => "sparkles",
        "checkBox" or "checkBoxView" => "check-square",
        "toggleSwitch" or "toggleSwitchView" => "toggle-left",
        "expander" or "expanderView" => "chevron-down",
        "tabStrip" or "tabStripView" => "folder-kanban",
        "comboBox" or "comboBoxView" => "chevrons-up-down",
        "listBox" or "listBoxView" => "list",
        "searchBox" or "searchBoxView" => "search",
        "form" or "formView" => "file-spreadsheet",
        "slider" or "sliderView" => "sliders-horizontal",
        "liveChart" or "liveChartView" or "chart" or GalleryPages.LiveChart => "bar-chart-2",
        "queryTable" or "queryTableView" or "dataTable" or GalleryPages.TableQuery => "table",
        "kanban" or "kanbanView" => "columns-3",
        "stepper" or "stepperView" => "git-commit-horizontal",
        "tree" or "treeView" or "jsonTree" => "folder-tree",
        "canvas" or "canvasView" => "pen-tool",
        "codeDiff" or "codeDiffView" or "diffCard" => "git-compare",
        "chatThread" or "chatThreadView" or "conversation" or "threadRow" => "messages-square",
        "masterDetail" => "panel-left",
        "workbenchPage" or "appShell" => "app-window",
        "settingsPage" or "settingsSection" or "settingRow" => "settings",
        "appTile" => "layout-grid",
        "brainScene" => "brain-circuit",
        "webBrowser" => "globe",
        _ when page.Group == GalleryPages.Scenario => "message-circle",
        _ when page.Group == GalleryPages.ControlNeuron => "cpu",
        _ => "box",
    };

    public static string SubtitleOf(GalleryPage page) => page.Id switch
    {
        "control.button" => "Interactive ButtonNeuron (`IButtonControl`) with primary/secondary/ghost/danger presets, click counter state, and `OnClick` command redirect.",
        "checkBox" => "Boolean `CheckBoxNeuron` (`ICheckBoxControl`) backed by `NakedCheckbox` + `Mix` tokens with controlled and uncontrolled modes.",
        "toggleSwitch" => "Tactile `ToggleSwitchNeuron` (`IToggleSwitchControl`) demonstrating autonomous neuron state alongside parent-controlled `ICommandRedirect`.",
        "expander" => "Collapsible `ExpanderNeuron` (`IExpanderControl`) with smooth height animation and data-node disclosure slot.",
        "tabStrip" => "Segmented `TabStripNeuron` (`ITabStripControl`) with roving arrow-key focus, icons, count badges, and `OnSelect` redirect.",
        "comboBox" => "Accessible `ComboBoxNeuron` (`IComboBoxControl`) backed by `NakedSelect` with auto-search on long option lists.",
        "listBox" => "WinUI-grade `ListBoxNeuron` (`IListBoxControl`) supporting grouped headers, soft accent selection pills, `BrandVisuals` app icons, and semantic status badges.",
        "searchBox" => "Debounced `SearchBoxNeuron` (`ISearchBoxControl`) with single-line ellipsis placeholder, Escape-to-clear, and `OnSearch` redirect.",
        "form" => "Transactional `FormNeuron` (`IFormControl`) with client-side vault sealing (`secret://`) so raw secrets never enter journaled commands.",
        "slider" => "Continuous/stepped `SliderNeuron` (`ISliderControl`) with optimistic drag tracking and `tabularFigures` value readout.",
        "liveChart" or GalleryPages.LiveChart => "Streaming `LiveChartNeuron` (`ILiveChartControl`) retaining a bounded 200-point ring buffer with idempotent event-id deduplication.",
        "queryTable" or GalleryPages.TableQuery => "Server-paged `QueryTableNeuron` (`IQueryTableControl`) supporting `ITableSource` queries as well as selectable inline rows.",
        "kanban" => "Multi-column `KanbanNeuron` (`IKanbanControl`) with WIP limits and parent-verified `MoveCard` transitions.",
        "stepper" => "Stage progression `StepperNeuron` (`IStepperControl`) with semantic step states (`Done`, `Active`, `Error`, `Pending`).",
        "tree" => "Hierarchical `TreeNeuron` (`ITreeControl`) with folder expansion gates and single-item selection.",
        "canvas" => "Vector diagramming `CanvasNeuron` (`IMarkdrawCanvas`) with Mermaid import and node/edge manipulation commands.",
        "codeDiff" => "Unified/split `DiffNeuron` (`IDiffControl`) with review rounds and inline line comments.",
        "chatThread" => "Multimodal `ChatThreadNeuron` (`IChatThreadControl`) powering `@ino` conversations, tool activities, and inline approval cards.",
        "masterDetail" => "Canonical WinUI 3 `ListDetailsView` window template (`MasterDetailNode`) with recessed filter/list pane and animated detail stage.",
        "workbenchPage" => "Canonical studio/IDE page template (`WorkbenchPageNode`) guaranteeing deterministic 100%-height `Expanded` stage layout.",
        _ when page.Group == GalleryPages.Scenario => $"Live `IChatThreadControl` scenario verifying `{page.Title}` states and signal telemetry.",
        _ => $"Declarative `{page.Id}` view node rendered with `UiTokens` and `UiMixTokens`.",
    };

    public static string? CSharpSnippetOf(GalleryPage page) => page.Id switch
    {
        "control.button" => """
            // Autonomous or Parent-Redirected Button ControlNeuron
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
            // Uncontrolled (stores own state & publishes Toggled):
            ui.Toggle("wifi", "Wi-Fi", onContent: "On", offContent: "Off");

            // Controlled via ICommandRedirect (0 FollowChild boilerplate):
            ui.Toggle("dark-mode", "Dark Mode", isOn: state.DarkMode,
                onChange: Sends(new SetDarkMode()));
            """,
        "tabStrip" => """
            var ui = this.Controls();
            ui.Tabs("view-tabs", [
                new("all", "All", Icon: "layers"),
                new("skills", "Skills", Icon: "sparkles", Badge: "3"),
                new("apps", "Apps", Icon: "layout-grid", Badge: "17"),
            ], selectedId: state.Tab, onSelect: Sends(new SelectTab()));
            """,
        "comboBox" => """
            var ui = this.Controls();
            ui.Select("studio-picker", "Active Studio", [
                new("photocraft", "PhotoCraft", Subtitle: "Layered Raster Studio"),
                new("filmcraft", "FilmCraft", Subtitle: "Non-Linear Video Editor"),
            ], selectedId: state.StudioId, onSelect: Sends(new SwitchStudio()));
            """,
        "listBox" => """
            var ui = this.Controls();
            ui.ListView("catalog", [
                new("aspire", ".NET Aspire", "Distributed app orchestrator",
                    Group: "Developer", Icon: "brand:aspire", Badge: "Installed", BadgeTone: "done"),
                new("photocraft", "PhotoCraft", "Layered raster & RAW grading",
                    Group: "Creative Studio", Icon: "artcraft:photocraft", Badge: "v1.0", BadgeTone: "accent"),
            ], selectedId: state.SelectedId, showAppIcons: true, onSelect: Sends(new SelectCatalogItem()));
            """,
        "searchBox" => """
            var ui = this.Controls();
            ui.SearchBox("search", "Search skills, apps, or neurons…",
                value: state.SearchQuery,
                onSearch: Sends(new FilterCatalog()));
            """,
        "form" => """
            Child<IFormControl, FormProps>("api-key-form", new FormProps([
                new("provider", "Provider", Placeholder: "Anthropic"),
                new("apiKey", "API Key", FormFieldKind.Secret, Placeholder: "Sealed in vault as secret://…"),
            ], SubmitLabel: "Connect Provider", OnSubmit: Sends(new SaveProviderConnection())));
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
                title: skill.DisplayName,
                subtitle: "Reactive C# skill with paired BDD .feature verification",
                toolbar: ui.Tabs("files", tabs, state.ActiveTab, onSelect: Sends(new SelectSkillTab())),
                stage: CodeBlock(skill.FileName, skill.CSharpSource, "csharp"));
            """,
        _ => null,
    };

    public static Node RenderCodeCard(string snippet)
        => CodeBlock("C# Neuron UI Kit SDK", snippet, "csharp", maxHeight: 220);
}
