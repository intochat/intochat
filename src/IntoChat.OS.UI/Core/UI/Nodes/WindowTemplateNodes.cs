namespace DigitalBrain.UI;

[ViewNode("masterDetail")]
public sealed record MasterDetailNode(
    [Showcase("""{"kind":"masterDetail","key":"catalog-shell","title":"Marketplace","subtitle":"Verified skills and workspace apps.","masterWidth":336,"automationName":"Marketplace","master":{"kind":"text","value":"Catalog items"},"detail":{"kind":"emptyState","title":"Select an item","body":"Choose a skill or app from the list to inspect details."}}""")]
    string Key,
    string Title,
    Node Master,
    Node Detail,
    string? Subtitle = null,
    Node? HeaderActions = null,
    Node? Banner = null,
    double MasterWidth = 340,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrEmpty(AutomationName) ? AutomationName : (!string.IsNullOrEmpty(Title) ? Title : Key);
}

[ViewNode("workbenchPage")]
public sealed record WorkbenchPageNode(
    [Showcase("""{"kind":"workbenchPage","key":"skill-workbench","title":"ino-router","subtitle":"Routes incoming conversation messages","automationName":"ino-router","stage":{"kind":"card","title":"ino-router.cs","children":[{"kind":"text","value":"await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct)) {}"}]}}""")]
    string Key,
    string Title,
    Node Stage,
    string? Subtitle = null,
    Node? HeaderActions = null,
    Node? Toolbar = null,
    Node? Banner = null,
    bool PadStage = true,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrEmpty(AutomationName) ? AutomationName : (!string.IsNullOrEmpty(Title) ? Title : Key);
}
