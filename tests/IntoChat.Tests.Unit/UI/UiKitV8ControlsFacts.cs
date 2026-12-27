using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Rules;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Tests.Unit.UI;

public sealed class UiKitV8ControlsFacts
{
    [Fact]
    public void All19UiV8ControlsRoundTripUnderAotUiCoreJsonContext()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(Node));
        var cmd = new Command(".", "test.act");
        var hoverCmd = new Command(".", "ui.control.hovered");
        var menuItems = new[]
        {
            new MenuItemNode("edit", "Edit", "pencil", "Ctrl+E", Command: cmd),
            new MenuItemNode("delete", "Delete", "trash", Danger: true, DividerBefore: true, Command: cmd),
        };
        var groupItems = new[]
        {
            new ButtonGroupItem("left", "Left", "align-left", "Align left"),
            new ButtonGroupItem("center", "Center", "align-center", "Align center"),
        };
        var comboOptions = new[]
        {
            new ComboBoxOption("fast", "Fast", "zap", "Lowest latency"),
            new ComboBoxOption("accurate", "Accurate", "target", "Best quality"),
        };

        Node[] v8Nodes =
        [
            new ToggleButton("tb:pin", "Pin", IsPressed: true, Icon: "pin", OnToggle: cmd, Tooltip: "Pin panel", Size: ControlSize.Sm, OnHover: hoverCmd),
            new SplitButton("sb:run", "Run", menuItems, Kind: ButtonKind.Primary, Icon: "play", Command: cmd, OnSelectItem: cmd, Tooltip: "Run task", Size: ControlSize.Md, Loading: true),
            new DropDownButton("dd:export", "Export", menuItems, Kind: ButtonKind.Secondary, Icon: "download", OnSelectItem: cmd, Tooltip: "Export data", Size: ControlSize.Sm),
            new ButtonGroup("bg:align", groupItems, SelectedId: "left", OnSelect: cmd, Tooltip: "Alignment", Size: ControlSize.Sm),
            new MenuFlyout("mf:ctx", menuItems, OnSelect: cmd, Open: true),
            new SearchBox("search:files", Value: "report", Placeholder: "Search files...", ShortcutHint: "Ctrl+K", LiveChange: true, OnSubmit: cmd, OnChange: cmd, Tooltip: "Filter"),
            new PasswordBox("pw:key", "API Key", Value: "sk-123", Placeholder: "Enter key", Sealed: true, Revealable: true, Helper: "Stored in vault", OnSubmit: cmd),
            new PinInput("pin:otp", Length: 6, Value: "123456", Helper: "6-digit code", Masked: true, OnSubmit: cmd),
            new TextArea("ta:notes", "Notes", Value: "Line 1\nLine 2", Placeholder: "Write notes...", MaxLength: 500, MaxLines: 6, Helper: "Markdown supported", LiveChange: true, OnSubmit: cmd),
            new NumberBox("num:tokens", Value: 4096, Label: "Max Tokens", Min: 256, Max: 32768, Step: 256, Unit: "tok", OnChange: cmd, Tooltip: "Context limit"),
            new TagInput("tags:labels", ["ai", "orleans"], Label: "Tags", Placeholder: "Add tag...", OnChange: cmd),
            new FileDropZone("drop:docs", "Drop PDF or CSV files here", AcceptHint: ".pdf, .csv", BrowseLabel: "Browse files", OnSelect: cmd),
            new RadioGroup("radio:mode", comboOptions, Label: "Mode", SelectedId: "fast", Horizontal: true, OnSelect: cmd),
            new SegmentedControl("seg:view", comboOptions, SelectedId: "accurate", OnSelect: cmd, Size: ControlSize.Sm),
            new RangeSlider("range:budget", Start: 10, End: 80, Min: 0, Max: 100, Label: "Budget", Step: 5, Prefix: "$", Unit: "/mo", OnChange: cmd),
            new DatePicker("date:due", Label: "Due Date", ValueIso: "2026-12-27", Presets: ["Today", "Tomorrow"], OnSelect: cmd),
            new TimePicker("time:remind", Label: "Reminder", Value: "09:30", Presets: ["09:00", "14:00"], OnSelect: cmd),
            new ColorPicker("color:accent", Label: "Accent", ValueHex: "#1F5EFF", Swatches: ["#1F5EFF", "#10B981"], OpacityPercent: 100, OnSelect: cmd),
            new ChatComposer("chat:main", Mode: "idle", Value: "Hello", Placeholder: "Ask anything...", ModelLabel: "Gemini", Attachments: ["spec.md"], VoiceStatus: "ready", OnSubmit: cmd, OnStop: cmd, OnAttach: cmd, OnSelectModel: cmd),
        ];

        Assert.Equal(19, v8Nodes.Length);
        var seenKinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in v8Nodes)
        {
            Assert.IsAssignableFrom<IUIControl>(node);
            Assert.IsAssignableFrom<UIControl>(node);

            var json = JsonSerializer.Serialize(node, options);
            using var doc = JsonDocument.Parse(json);
            Assert.True(seenKinds.Add(doc.RootElement.GetProperty("kind").GetString()!));

            var roundTripped = JsonSerializer.Deserialize<Node>(json, options);
            Assert.Equal(node, roundTripped);
        }

        Assert.Equal(19, seenKinds.Count);
    }

    [Fact]
    public void ExistingControlsInheritUIControlHierarchy()
    {
        var cmd = new Command(".", "test.act");
        Assert.IsAssignableFrom<ActionControl>(new Button("b1", "Save", cmd));
        Assert.IsAssignableFrom<ActionControl>(new IconButton("ib1", "check", "Save", cmd));
        Assert.IsAssignableFrom<ActionControl>(new HyperlinkPill("hp1", "Open", null, null, Command: cmd));
        Assert.IsAssignableFrom<InputControl>(new TextBox("tb1", "Name"));
        Assert.IsAssignableFrom<InputControl>(new Toggle("t1", "Enabled", true, cmd));
        Assert.IsAssignableFrom<InputControl>(new CheckBox("cb1", "Accept", false, cmd));
        Assert.IsAssignableFrom<InputControl>(new Slider("sl1", "Volume", 50, 0, 100, cmd));
        Assert.IsAssignableFrom<InputControl>(new Select("sel1", "Theme", "dark", [new ComboBoxOption("dark", "Dark")], cmd));
        Assert.IsAssignableFrom<InputControl>(new InlineSave("is1", "Endpoint", "http://localhost"));
        Assert.IsAssignableFrom<InputControl>(new FilterChipBar("fc1", [new FilterChipItem("all", "All")], cmd));
    }

    [Fact]
    public void ButtonAndIconButtonDefaultToClickedSignalWhenNoCommandOrIntentGiven()
    {
        var button = new Button("btn:save", "Save");
        Assert.NotNull(button.Command);
        Assert.Null(button.Intent);
        Assert.Equal("ui.control.clicked", button.Command.Signal);
        Assert.Equal("btn:save", button.Command.Args!.Value.GetProperty("key").GetString());

        var iconButton = new IconButton("ib:close", "x", "Close");
        Assert.NotNull(iconButton.Command);
        Assert.Null(iconButton.Intent);
        Assert.Equal("ui.control.clicked", iconButton.Command.Signal);
        Assert.Equal("ib:close", iconButton.Command.Args!.Value.GetProperty("key").GetString());

        var cmd = new Command(".", "test.act");
        var intent = new Intent(IntentKind.Copy, "abc");
        Assert.Throws<ArgumentException>(() => new Button("btn:bad", "Bad", cmd, intent));
        Assert.Throws<ArgumentException>(() => new IconButton("ib:bad", "x", "Bad", cmd, intent));
    }

    [Fact]
    public void FluentUIControlExtensionsApplyMetadataAndGuards()
    {
        var brokenRule = new StubRule("quota", true, "Quota exceeded");
        var okRule = new StubRule("quota", false, "Quota exceeded");

        var toggle = new ToggleButton("tb:sync", "Sync")
            .WithTooltip("Sync workspace")
            .WithSize(ControlSize.Lg)
            .WithHover(new Hovered("tb:sync", true))
            .VisibleWhen(true)
            .Guard(brokenRule);

        Assert.Equal("Sync workspace", toggle.Tooltip);
        Assert.Equal(ControlSize.Lg, toggle.Size);
        Assert.NotNull(toggle.OnHover);
        Assert.Equal("ui.control.hovered", toggle.OnHover.Signal);
        Assert.True(toggle.Visible);
        Assert.False(toggle.Enabled);
        Assert.Equal("Quota exceeded", toggle.GuardReason);

        var search = new SearchBox("sb:q")
            .Guard(brokenRule);
        Assert.Equal("Quota exceeded", search.Error);
        Assert.True(search.Enabled);

        var okToggle = new ToggleButton("tb:ok", "OK")
            .DisabledWhen(false, "nope")
            .Guard(okRule);
        Assert.True(okToggle.Enabled);
        Assert.Null(okToggle.GuardReason);
    }

    private sealed record StubRule(string Name, bool IsBroken, string Reason) : Rule(Name)
    {
        public override bool Broken => IsBroken;
        public override string Message => Reason;
    }
}
