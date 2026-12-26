using ArtCraft.Software.Suite.Contracts;
using System.Text;
using System.Text.Json;
using ArtCraft.Software.Suite.Internal.Codecs;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;

namespace ArtCraft.Software.Suite.Internal;

internal sealed class GridCraftToolContributor(IGrainSignalSink? signalSink = null) : ISoftwareToolContributor
{
    public const string ToolName = "gridcraft_calculate_and_save_xlsx";

    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor(
            Name: ToolName,
            Description: "Load a CSV file, apply spreadsheet formulas, save an OpenXML .xlsx workbook to disk, and open it in GridCraft.",
            RequiresApproval: false),
    ];

    public async Task<string> InvokeAsync(
        BrainId brain,
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default)
    {
        if (!string.Equals(toolName, ToolName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Unknown GridCraft tool '{toolName}'.", nameof(toolName));
        }

        var csvPath = arguments.TryGetProperty("csvPath", out var csvProp) ? csvProp.GetString() : null;
        var xlsxPath = arguments.TryGetProperty("xlsxPath", out var xlsxProp) ? xlsxProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(csvPath) || string.IsNullOrWhiteSpace(xlsxPath))
        {
            throw new ArgumentException("Both 'csvPath' and 'xlsxPath' are required.");
        }

        var csvText = await File.ReadAllTextAsync(csvPath, Encoding.UTF8, ct);
        var wb = GridCraftWorkbook.LoadCsv(csvText);

        if (arguments.TryGetProperty("cells", out var cellsProp) && cellsProp.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in cellsProp.EnumerateObject())
            {
                wb.SetCell(prop.Name, prop.Value.GetString() ?? string.Empty);
            }
        }

        var bytes = wb.ExportXlsxBytes();
        var dir = Path.GetDirectoryName(xlsxPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await File.WriteAllBytesAsync(xlsxPath, bytes, ct);

        if (signalSink is not null)
        {
            await signalSink.PublishAsync(
                new NeuronId(brain, IArtCraftStudio.TypeName, "gridcraft"),
                new WindowOpenRequested("gridcraft", xlsxPath, PopOut: true),
                ephemeral: true,
                ct);
        }

        return $"Saved {bytes.Length} bytes to {xlsxPath} ({wb.RowCount}x{wb.ColumnCount}).";
    }
}
