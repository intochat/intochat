using System.Text.Json;
using IntoChat.Sdk.Tools;

namespace Google.Software.Drive.Internal;

internal sealed class GoogleDriveToolContributor : ISoftwareToolContributor
{
    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor(
            "gdrive_search",
            "Search files and spreadsheets in Google Drive.",
            RequiresApproval: false),
        new SoftwareToolDescriptor(
            "gdrive_read",
            "Read metadata or text content of a Google Drive file.",
            RequiresApproval: false),
        new SoftwareToolDescriptor(
            "gdrive_open_inline",
            "Open a Google Drive file (such as an .xlsx spreadsheet) inline inside Chat via GridCraft.",
            RequiresApproval: false),
    ];

    public Task<string> InvokeAsync(BrainId brain, string toolName, JsonElement arguments, CancellationToken ct = default)
    {
        _ = brain;
        _ = ct;
        if (string.Equals(toolName, "gdrive_open_inline", StringComparison.OrdinalIgnoreCase))
        {
            var fileName = arguments.TryGetProperty("fileName", out var f) ? f.GetString() ?? "Workbook.xlsx" : "Workbook.xlsx";
            var uri = arguments.TryGetProperty("uri", out var u) ? u.GetString() ?? $"storage://gdrive/{fileName}" : $"storage://gdrive/{fileName}";
            var appId = fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
                || fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                ? "gridcraft"
                : "files";
            return Task.FromResult(
                $"{{\"kind\":\"embedded_app\",\"appId\":\"{appId}\",\"title\":\"{fileName}\",\"documentPath\":\"{uri}\"}}");
        }

        return Task.FromResult(
            $"{{\"status\":\"auth_required\",\"connector\":\"google\",\"tool\":\"{toolName}\",\"actionUrl\":\"settings/connections\",\"message\":\"Connect Google Workspace in Settings -> Connections & MCP to access Drive.\"}}");
    }
}
