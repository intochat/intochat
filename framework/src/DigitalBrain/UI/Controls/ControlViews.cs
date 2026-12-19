namespace DigitalBrain.UI.Controls;

public sealed record ButtonState
{
    [Showcase("""{"kind":"buttonControlView","key":"send","clickCount":0,"props":{"label":"Send","tone":"primary","isEnabled":true,"automationName":"Send message"}}""")]
    [Showcase("""{"kind":"buttonControlView","key":"locked","clickCount":2,"props":{"label":"Unavailable","isEnabled":false,"automationName":"Unavailable action"}}""")]
    public int ClickCount { get; init; }
}

[ViewNode("buttonControlView")]
public sealed record ButtonView(string Key, int ClickCount) : Node;

public sealed record CheckBoxState
{
    [Showcase("""{"kind":"checkBoxView","key":"terms","isOn":false,"props":{"label":"I accept the terms","isEnabled":true,"automationName":"Accept the terms"}}""")]
    [Showcase("""{"kind":"checkBoxView","key":"locked","isOn":true,"props":{"label":"Managed by your organisation","isEnabled":false,"automationName":"Managed setting"}}""")]
    public bool IsOn { get; init; }
}

[ViewNode("checkBoxView")]
public sealed record CheckBoxView(string Key, bool IsOn) : Node;

public sealed record ComboBoxState
{
    [Showcase("""{"kind":"comboBoxView","key":"theme","selectedId":"dark","props":{"header":"Theme","options":[{"id":"light","label":"Light"},{"id":"dark","label":"Dark"},{"id":"system","label":"Use system setting"}],"isEnabled":true,"automationName":"Theme"}}""")]
    [Showcase("""{"kind":"comboBoxView","key":"region","selectedId":"eu","props":{"header":"Data region","options":[{"id":"eu","label":"Europe"},{"id":"us","label":"United States"}],"isEnabled":false,"automationName":"Data region"}}""")]
    public string? SelectedId { get; init; }
}

[ViewNode("comboBoxView")]
public sealed record ComboBoxView(string Key, string? SelectedId) : Node;

public sealed record ExpanderState
{
    [Showcase("""{"kind":"expanderView","key":"advanced","isExpanded":true,"props":{"header":"Advanced options","isEnabled":true,"automationName":"Advanced options","children":[{"kind":"text","value":"Shown while expanded."}]}}""")]
    [Showcase("""{"kind":"expanderView","key":"details","isExpanded":false,"props":{"header":"Details","isEnabled":true,"automationName":"Details","children":[{"kind":"text","value":"Hidden until expanded."}]}}""")]
    public bool IsExpanded { get; init; }
}

[ViewNode("expanderView")]
public sealed record ExpanderView(string Key, bool IsExpanded) : Node;

public sealed record KanbanState
{
    [Showcase("""{"kind":"kanbanView","key":"work","selectedCardId":"ship","props":{"title":"Release","columns":[{"id":"todo","title":"To do"},{"id":"doing","title":"Doing","wipLimit":2},{"id":"done","title":"Done","icon":"check"}],"cards":[{"id":"write","columnId":"todo","title":"Write notes","tag":"docs"},{"id":"ship","columnId":"doing","title":"Ship 2.0","subtitle":"Due Friday","assignee":"Ada"},{"id":"plan","columnId":"done","title":"Plan"}],"isEnabled":true,"automationName":"Release board"}}""")]
    [Showcase("""{"kind":"kanbanView","key":"locked","selectedCardId":null,"props":{"title":"Archive","columns":[{"id":"done","title":"Done"}],"cards":[{"id":"old","columnId":"done","title":"Old work"}],"isEnabled":false,"automationName":"Archive board"}}""")]
    public string? SelectedCardId { get; init; }
}

[ViewNode("kanbanView")]
public sealed record KanbanView(string Key, string? SelectedCardId) : Node;

public sealed record ListBoxState
{
    [Showcase("""{"kind":"listBoxView","key":"devices","selectedId":"laptop","props":{"items":[{"id":"laptop","title":"Laptop","subtitle":"Last seen today"},{"id":"phone","title":"Phone","subtitle":"Last seen yesterday"},{"id":"tablet","title":"Tablet"}],"selectionMode":"Single","isEnabled":true,"automationName":"Devices"}}""")]
    [Showcase("""{"kind":"listBoxView","key":"history","props":{"items":[{"id":"1","title":"Signed in","subtitle":"09:12"},{"id":"2","title":"Key rotated","subtitle":"08:40"}],"selectionMode":"None","isEnabled":true,"automationName":"History"}}""")]
    public string? SelectedId { get; init; }
}

[ViewNode("listBoxView")]
public sealed record ListBoxView(string Key, string? SelectedId) : Node;

public sealed record SearchBoxState
{
    [Showcase("""{"kind":"searchBoxView","key":"filter","query":"","props":{"placeholder":"Search skills and apps…","isEnabled":true,"automationName":"Search skills and apps"}}""")]
    [Showcase("""{"kind":"searchBoxView","key":"active-search","query":"aspire","props":{"placeholder":"Filter items…","value":"aspire","isEnabled":true,"automationName":"Filter items"}}""")]
    public string Query { get; init; } = "";
}

[ViewNode("searchBoxView")]
public sealed record SearchBoxView(string Key, string Query = "") : Node;

public sealed record SliderControlState
{
    [Showcase("""{"kind":"sliderView","key":"volume","value":40,"props":{"label":"Volume","min":0,"max":100,"step":5,"unit":"%","isEnabled":true,"automationName":"Volume"}}""")]
    [Showcase("""{"kind":"sliderView","key":"locked","value":null,"props":{"label":"Temperature","min":0,"max":2,"step":0.1,"unit":"","isEnabled":false,"automationName":"Temperature","value":0.7}}""")]
    public double? Value { get; init; }
}

[ViewNode("sliderView")]
public sealed record SliderView(string Key, double? Value) : Node;

public sealed record StepperControlState
{
    [Showcase("""{"kind":"stepperView","key":"release","activeStepId":"build","props":{"steps":[{"id":"plan","label":"Plan","status":"Done"},{"id":"build","label":"Build","status":"Active","description":"Compiling"},{"id":"test","label":"Test","status":"Error"},{"id":"ship","label":"Ship","status":"Pending"}],"title":"Release","isEnabled":true,"automationName":"Release steps"}}""")]
    [Showcase("""{"kind":"stepperView","key":"locked","activeStepId":null,"props":{"steps":[{"id":"a","label":"Draft","status":"Done"},{"id":"b","label":"Skipped","status":"Skipped"}],"isEnabled":false,"automationName":"Draft steps"}}""")]
    public string? ActiveStepId { get; init; }
}

[ViewNode("stepperView")]
public sealed record StepperView(string Key, string? ActiveStepId) : Node;

public sealed record TabStripState
{
    [Showcase("""{"kind":"tabStripView","key":"sections","selectedId":"general","props":{"items":[{"id":"general","label":"General","icon":"settings"},{"id":"privacy","label":"Privacy","icon":"lock"},{"id":"about","label":"About"}],"isEnabled":true,"automationName":"Settings sections"}}""")]
    [Showcase("""{"kind":"tabStripView","key":"locked","selectedId":"day","props":{"items":[{"id":"day","label":"Day"},{"id":"week","label":"Week"}],"isEnabled":false,"automationName":"Range"}}""")]
    public string? SelectedId { get; init; }
}

[ViewNode("tabStripView")]
public sealed record TabStripView(string Key, string? SelectedId) : Node;

public sealed record ToggleSwitchState
{
    [Showcase("""{"kind":"toggleSwitchView","key":"dark-mode","isOn":true,"props":{"label":"Dark mode","onContent":"On","offContent":"Off","isEnabled":true,"automationName":"Dark mode"}}""")]
    [Showcase("""{"kind":"toggleSwitchView","key":"wifi","isOn":false,"props":{"label":"Wi-Fi","isEnabled":false,"automationName":"Wi-Fi"}}""")]
    public bool IsOn { get; init; }
}

[ViewNode("toggleSwitchView")]
public sealed record ToggleSwitchView(string Key, bool IsOn) : Node;
