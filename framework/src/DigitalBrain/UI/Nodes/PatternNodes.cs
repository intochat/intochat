using System.Text.Json.Serialization;
using DigitalBrain.UI.Commands;

namespace DigitalBrain.UI;


[ViewNode("settingsPage")]
public sealed record SettingsPageNode(
    [Showcase("""{"kind":"settingsPage","key":"apps-notes","title":"Notes","line":"Pages and lists you keep.","backLabel":"Apps","automationName":"Notes","sections":[{"kind":"settingsSection","key":"assistant","label":"Assistant access","automationName":"Assistant access","children":[{"kind":"settingRow","key":"assistant-use","label":"The assistant can use this app","help":"It reads your notes when you ask about them.","automationName":"The assistant can use this app"}]}]}""")]
    string Key,
    string Title,
    IReadOnlyList<Node> Sections,
    string? Line = null,
    string? BackLabel = null,
    Command? Back = null,
    Node? Meta = null,
    Node? Trailing = null,
    bool Danger = false,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Title : AutomationName;

    public bool Equals(SettingsPageNode? other) => other is not null && Key == other.Key && Title == other.Title && Line == other.Line
        && BackLabel == other.BackLabel && Equals(Back, other.Back) && Equals(Meta, other.Meta) && Equals(Trailing, other.Trailing)
        && Danger == other.Danger && AutomationName == other.AutomationName && Sections.SequenceEqual(other.Sections);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Sections.Count);
}

[ViewNode("settingsSection")]
public sealed record SettingsSectionNode(
    [Showcase("""{"kind":"settingsSection","key":"connection","label":"Connection","automationName":"Connection","children":[{"kind":"settingRow","key":"url","label":"URL","help":"https://notes.example.com","automationName":"URL"}]}""")]
    string Key,
    string Label,
    IReadOnlyList<Node> Children,
    Node? Trailing = null,
    string? Description = null,
    bool Flat = false,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Label : AutomationName;

    public bool Equals(SettingsSectionNode? other) => other is not null && Key == other.Key && Label == other.Label
        && Equals(Trailing, other.Trailing) && Description == other.Description && Flat == other.Flat
        && AutomationName == other.AutomationName && Children.SequenceEqual(other.Children);

    public override int GetHashCode() => HashCode.Combine(Key, Label, Children.Count);
}

[ViewNode("settingRow")]
public sealed record SettingRowNode(
    [Showcase("""{"kind":"settingRow","key":"ask","label":"Ask before changes","help":"Creating, updating or deleting waits for your OK.","automationName":"Ask before changes"}""")]
    string Key,
    string Label,
    string? Help = null,
    Node? Control = null,
    Node? Below = null,
    string? Icon = null,
    string? Tag = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Label : AutomationName;
}

[ViewNode("threadRow")]
public sealed record ThreadRowNode(
    [Showcase("""{"kind":"threadRow","key":"assistant","title":"Assistant","icon":"messages-square","preview":"Here are your three open tasks.","active":true,"pinned":true,"automationName":"Assistant"}""")]
    string Key,
    string Title,
    string Icon,
    Command? Command = null,
    string? Preview = null,
    bool Active = false,
    int Unread = 0,
    bool Working = false,
    bool Pinned = false,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Title : AutomationName;
}

[ViewNode("errorBoundary")]
public sealed record ErrorBoundaryNode(
    [Showcase("""{"kind":"errorBoundary","title":"Could not load section","message":"The component did not respond in time.","detail":"Status 503 Service Unavailable after 1 retry.","retry":{"kind":"button","key":"retry","label":"Retry","command":{"target":".","signal":"Retry"},"tone":"neutral","automationName":"Retry"},"automationName":"Could not load section"}""")]
    string Title,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Button? Retry = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Title : AutomationName;
}

[ViewNode("masteryBadge")]
public sealed record MasteryBadgeNode(
    [Showcase("""{"kind":"masteryBadge","label":"Mastered","passRate":0.96,"ece":0.03,"state":"mastered","bddPassed":12,"bddTotal":12,"automationName":"Skill mastery: Mastered"}""")]
    [Showcase("""{"kind":"masteryBadge","label":"Inhibited (-1.0f)","passRate":0.45,"ece":0.21,"state":"inhibited","bddPassed":5,"bddTotal":12,"automationName":"Skill mastery: Inhibited"}""")]
    string Label,
    double PassRate = 0,
    double Ece = 0,
    string State = "pending",
    int BddPassed = 0,
    int BddTotal = 0,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Label : AutomationName;
}
