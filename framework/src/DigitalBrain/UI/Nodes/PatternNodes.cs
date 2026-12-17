using System.Text.Json.Serialization;
using DigitalBrain.UI.Commands;

namespace DigitalBrain.UI;

// The designed patterns screens are composed of (DESIGN.md settings anatomy and Ino sidebar): a screen picks the pattern, the
// client draws the pixels, so every screen gets the same rows, labels and spacing.

/// <summary>A settings or app page: back link, page title (30/800), one line, a meta line, a trailing action, then its sections.</summary>
/// <param name="Key">The page's key.</param>
/// <param name="Title">The page title.</param>
/// <param name="Sections">The page's sections, top to bottom (usually <see cref="SettingsSectionNode"/>s).</param>
/// <param name="Line">One line under the title; null draws none.</param>
/// <param name="BackLabel">The back link's text ("Apps"); null draws no back link.</param>
/// <param name="Back">What the back link does.</param>
/// <param name="Meta">A line under <paramref name="Line"/>, such as a status word and a count.</param>
/// <param name="Trailing">An action at the right of the title, such as Open app.</param>
/// <param name="Danger">Draws the title in the error colour (Danger zone).</param>
/// <param name="AutomationName">The accessible name; empty falls back to <paramref name="Title"/>.</param>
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
    /// <summary>The accessible name: the title unless one is given.</summary>
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Title : AutomationName;

    /// <inheritdoc />
    public bool Equals(SettingsPageNode? other) => other is not null && Key == other.Key && Title == other.Title && Line == other.Line
        && BackLabel == other.BackLabel && Equals(Back, other.Back) && Equals(Meta, other.Meta) && Equals(Trailing, other.Trailing)
        && Danger == other.Danger && AutomationName == other.AutomationName && Sections.SequenceEqual(other.Sections);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Title, Sections.Count);
}

/// <summary>A group of rows: an UPPERCASE group label (11.5/700) over one hairline panel of rows.</summary>
/// <param name="Key">The section's key.</param>
/// <param name="Label">The group label.</param>
/// <param name="Children">The rows in the panel, usually <see cref="SettingRowNode"/>s.</param>
/// <param name="Trailing">Something at the right of the label, such as a count or an "All on" link.</param>
/// <param name="Description">A line under the panel; null draws none.</param>
/// <param name="Flat">Draws the rows without the panel (a section of free content).</param>
/// <param name="AutomationName">The accessible name; empty falls back to <paramref name="Label"/>.</param>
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
    /// <summary>The accessible name: the label unless one is given.</summary>
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Label : AutomationName;

    /// <inheritdoc />
    public bool Equals(SettingsSectionNode? other) => other is not null && Key == other.Key && Label == other.Label
        && Equals(Trailing, other.Trailing) && Description == other.Description && Flat == other.Flat
        && AutomationName == other.AutomationName && Children.SequenceEqual(other.Children);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Label, Children.Count);
}

/// <summary>One setting: label and one help line on the left, the control on the right, hairline above.</summary>
/// <param name="Key">The row's key.</param>
/// <param name="Label">The row label.</param>
/// <param name="Help">One help line; null draws none.</param>
/// <param name="Control">The control at the right (a switch, a button, a value).</param>
/// <param name="Below">Full-width content under the row (a schema, a list).</param>
/// <param name="Icon">A Lucide icon before the label; null draws none.</param>
/// <param name="Tag">A small word after the label ("Reads", "Changes").</param>
/// <param name="AutomationName">The accessible name; empty falls back to <paramref name="Label"/>.</param>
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
    /// <summary>The accessible name: the label unless one is given.</summary>
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Label : AutomationName;
}

/// <summary>One thread in a chat sidebar: a 32 px row (44 with a preview), the active one raised as a card, status as an icon.</summary>
/// <param name="Key">The row's key.</param>
/// <param name="Title">The thread's title.</param>
/// <param name="Icon">A Lucide icon for the thread's kind.</param>
/// <param name="Command">What a tap does (switch to the thread).</param>
/// <param name="Preview">The thread's latest line; null draws one line.</param>
/// <param name="Active">The open thread.</param>
/// <param name="Unread">Unread messages; 0 draws none.</param>
/// <param name="Working">An agent is answering in it.</param>
/// <param name="Pinned">Draws a pin icon at the right.</param>
/// <param name="AutomationName">The accessible name; empty falls back to <paramref name="Title"/>.</param>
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
    /// <summary>The accessible name: the title unless one is given.</summary>
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Title : AutomationName;
}

/// <summary>Recoverable error boundary card displaying a plain-English summary, optional expandable technical details, and an optional retry action.</summary>
/// <param name="Title">Short plain-English error heading.</param>
/// <param name="Message">Sanitized recovery summary explaining what went wrong.</param>
/// <param name="Detail">Optional technical diagnostic detail shown in an expandable Details dialog.</param>
/// <param name="Retry">Optional retry <see cref="Button"/> action.</param>
/// <param name="AutomationName">The accessible name; falls back to <paramref name="Title"/> when empty.</param>
[ViewNode("errorBoundary")]
public sealed record ErrorBoundaryNode(
    [Showcase("""{"kind":"errorBoundary","title":"Could not load section","message":"The component did not respond in time.","detail":"Status 503 Service Unavailable after 1 retry.","retry":{"kind":"button","key":"retry","label":"Retry","command":{"target":".","signal":"Retry"},"tone":"neutral","automationName":"Retry"},"automationName":"Could not load section"}""")]
    string Title,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Button? Retry = null,
    string AutomationName = "") : Node
{
    /// <summary>The accessible name: falls back to <see cref="Title"/> when none is given.</summary>
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Title : AutomationName;
}

/// <summary>Certification and skill-mastery badge displaying pass@1 rate, calibration error (ECE), BDD scenario counts, and inhibition/mastery state.</summary>
/// <param name="Label">Display label (for example <c>"Mastered"</c> or <c>"Inhibited (-1.0f)"</c>).</param>
/// <param name="PassRate">Pass@1 evaluation score in <c>[0, 1]</c>.</param>
/// <param name="Ece">Expected calibration error in <c>[0, 1]</c>.</param>
/// <param name="State">Semantic mastery state (<c>"mastered"</c>, <c>"pending"</c>, <c>"inhibited"</c>, <c>"evaluating"</c>).</param>
/// <param name="BddPassed">Number of passing BDD scenarios.</param>
/// <param name="BddTotal">Total number of BDD scenarios.</param>
/// <param name="AutomationName">The accessible name; falls back to <paramref name="Label"/> when empty.</param>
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
    /// <summary>The accessible name: falls back to <see cref="Label"/> when none is given.</summary>
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Label : AutomationName;
}
