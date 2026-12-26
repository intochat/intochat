using IntoChat.Sdk.UI.Host;
namespace IntoChat.Software.Settings.Internal.Settings.Sections.Apps;

internal sealed record MemoryEntryView(
    string Id,
    string Kind,
    string Scope,
    string Trust,
    string Subject,
    string Text,
    int Importance,
    DateTimeOffset RecordedAt,
    string? Agent = null);

internal sealed record MemoryUndoEntry(
    string Id,
    string Kind,
    string Scope,
    string Subject,
    string Text,
    int Importance,
    string? Agent = null);

internal sealed record AppsSettingsState(
    AppTile[]? Apps = null,
    string ToolQuery = "",
    string? Error = null,
    string? OpenSchema = null,
    string MemoryQuery = "",
    string MemoryScope = "all",
    MemoryEntryView[]? MemoryItems = null,
    string[]? MemoryScopes = null,
    string? MemoryEditingId = null,
    MemoryUndoEntry? MemoryUndo = null,
    string? MemoryExportJson = null,
    string MemoryClearConfirmation = "",
    string? MemoryNotice = null,
    bool MemoryAvailable = true)
{
    public AppsSettingsState ToggleOpenSchema(string? rowId) => this with
    {
        OpenSchema = string.Equals(OpenSchema, rowId, StringComparison.Ordinal) ? null : rowId,
    };

    public AppsSettingsState SetMemoryScope(string? scope) => this with
    {
        MemoryScope = string.IsNullOrWhiteSpace(scope) ? "all" : scope.Trim(),
        MemoryEditingId = null,
        MemoryNotice = null,
        Error = null,
    };

    public AppsSettingsState ToggleMemoryEdit(string? itemId)
    {
        var id = string.IsNullOrWhiteSpace(itemId) ? null : itemId.Trim();
        return this with
        {
            MemoryEditingId = string.Equals(MemoryEditingId, id, StringComparison.Ordinal) ? null : id,
            Error = null,
        };
    }

    public string AppTitleOf(string app)
        => Apps?.FirstOrDefault(a => string.Equals(a.Id, app, StringComparison.OrdinalIgnoreCase))?.Title ?? app;
}