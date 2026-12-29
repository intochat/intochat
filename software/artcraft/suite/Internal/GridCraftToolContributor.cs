using System.Text;
using System.Text.Json;
using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal.Codecs;
using IntoChat.Invocation;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Telemetry;

namespace ArtCraft.Software.Suite.Internal;

internal sealed class GridCraftToolContributor(
    IStorageMounts? storageMounts = null,
    IGrainSignalSink? signalSink = null,
    ILocalFolderLeaseBroker? leaseBroker = null,
    StudioBridgeHub? bridgeHub = null) : ISoftwareToolContributor
{
    public const string ToolName = "gridcraft_calculate_and_save_xlsx";
    public const string OpenAndRecalculateToolName = "gridcraft_open_and_recalculate_xlsx";

    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor(
            Name: ToolName,
            Description: "Headless batch tool: load a CSV file, apply spreadsheet formulas, save an OpenXML .xlsx workbook to disk, and open/reload it in GridCraft.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"csvPath":{"type":"string","description":"Source CSV file path"},"xlsxPath":{"type":"string","description":"Destination .xlsx file path"},"cells":{"type":"object","description":"Map of cell address (e.g. B13) to value or formula (e.g. =SUM(B2:B12))"}},"required":["csvPath","xlsxPath"]}"""),
        new SoftwareToolDescriptor(
            Name: OpenAndRecalculateToolName,
            Description: "Headless batch tool: open an existing .xlsx or .csv workbook from a leased folder or path, apply cell formulas (e.g., =SUM(B2:B12)), save atomically back to disk, and open/reload it in GridCraft. Prefer artcraft_execute + artcraft_save when editing an already-open live GridCraft window.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"workbookPath":{"type":"string","description":"Full or leased path to the .xlsx or .csv workbook"},"cells":{"type":"object","description":"Optional map of cell address (e.g. B13) to value or formula"}},"required":["workbookPath"]}"""),
    ];

    public async Task<string> InvokeAsync(
        BrainId brain,
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default)
    {
        IntoChatTelemetry.ArtCraftToolInvocations.Add(
            1,
            new KeyValuePair<string, object?>("studio", "gridcraft"),
            new KeyValuePair<string, object?>("tool", toolName));
        if (string.Equals(toolName, ToolName, StringComparison.OrdinalIgnoreCase))
        {
            return await CalculateFromCsvAsync(brain, arguments, ct);
        }

        if (string.Equals(toolName, OpenAndRecalculateToolName, StringComparison.OrdinalIgnoreCase))
        {
            return await OpenAndRecalculateAsync(brain, arguments, ct);
        }

        throw new ArgumentException($"Unknown GridCraft tool '{toolName}'.", nameof(toolName));
    }

    private async Task<string> CalculateFromCsvAsync(BrainId brain, JsonElement arguments, CancellationToken ct)
    {
        var csvPath = arguments.TryGetProperty("csvPath", out var csvProp) ? csvProp.GetString() : null;
        var xlsxPath = arguments.TryGetProperty("xlsxPath", out var xlsxProp) ? xlsxProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(csvPath) || string.IsNullOrWhiteSpace(xlsxPath))
        {
            throw new ArgumentException("Both 'csvPath' and 'xlsxPath' are required.");
        }

        if (leaseBroker is not null)
        {
            csvPath = await leaseBroker.AuthorizePathAsync(brain, null, csvPath, writeAccess: false, ct);
            xlsxPath = await leaseBroker.AuthorizePathAsync(brain, null, xlsxPath, writeAccess: true, ct);
        }

        var csvText = await File.ReadAllTextAsync(csvPath, Encoding.UTF8, ct);
        var wb = GridCraftWorkbook.LoadCsv(csvText);
        ApplyCells(wb, arguments);

        var bytes = wb.ExportXlsxBytes();
        await WriteAtomicallyAsync(xlsxPath, bytes, ct);
        IntoChatTelemetry.StorageIoBytes.Add(bytes.Length);
        await NotifyWindowOpenAsync(brain, xlsxPath, ct);

        return $"Saved {bytes.Length} bytes to {xlsxPath} ({wb.RowCount}x{wb.ColumnCount}).";
    }

    private async Task<string> OpenAndRecalculateAsync(BrainId brain, JsonElement arguments, CancellationToken ct)
    {
        var workbookPath = arguments.TryGetProperty("workbookPath", out var wp) ? wp.GetString()
            : arguments.TryGetProperty("xlsxPath", out var xp) ? xp.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(workbookPath))
        {
            throw new ArgumentException("Parameter 'workbookPath' is required.");
        }

        var resolvedPath = workbookPath.Trim();
        if (Path.IsPathRooted(resolvedPath) && leaseBroker is not null)
        {
            resolvedPath = await leaseBroker.AuthorizePathAsync(brain, null, resolvedPath, writeAccess: true, ct);
        }

        byte[]? existingBytes = null;

        if (storageMounts is not null && !Path.IsPathRooted(resolvedPath))
        {
            var mounts = await storageMounts.ListAsync(brain, ct);
            foreach (var m in mounts)
            {
                var item = await m.Storage.ResolvePath(resolvedPath, ct);
                if (item is not null)
                {
                    var content = await m.Storage.Read(item.Id, null, ct);
                    existingBytes = content.Bytes.ToArray();
                    break;
                }
            }
        }

        if (existingBytes is null && File.Exists(resolvedPath))
        {
            existingBytes = await File.ReadAllBytesAsync(resolvedPath, ct);
        }

        var wb = existingBytes is { Length: > 0 } && resolvedPath.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
            ? GridCraftWorkbook.LoadXlsx(existingBytes)
            : existingBytes is { Length: > 0 }
                ? GridCraftWorkbook.LoadCsv(Encoding.UTF8.GetString(existingBytes))
                : new GridCraftWorkbook();

        var touched = ApplyCells(wb, arguments);
        var outBytes = wb.ExportXlsxBytes();
        await WriteAtomicallyAsync(resolvedPath, outBytes, ct);

        IntoChatTelemetry.StorageIoBytes.Add(outBytes.Length);
        await NotifyWindowOpenAsync(brain, resolvedPath, ct);

        var fileName = Path.GetFileName(resolvedPath);
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", "gridcraft_workbook");
            writer.WriteString("fileName", fileName);
            writer.WriteString("path", resolvedPath);
            writer.WriteString("brandAsset", "assets/brands/artcraft/gridcraft.png");
            writer.WriteNumber("bytes", outBytes.Length);
            writer.WritePropertyName("evaluated");
            writer.WriteStartObject();
            foreach (var cell in touched)
            {
                writer.WriteString(cell, wb.EvaluateDisplay(cell));
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static List<string> ApplyCells(GridCraftWorkbook wb, JsonElement arguments)
    {
        var touched = new List<string>();
        if (arguments.TryGetProperty("cells", out var cellsProp) && cellsProp.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in cellsProp.EnumerateObject())
            {
                wb.SetCell(prop.Name, prop.Value.GetString() ?? string.Empty);
                touched.Add(prop.Name.Trim().ToUpperInvariant());
            }
        }

        if (arguments.TryGetProperty("targetCell", out var tc)
            && arguments.TryGetProperty("formula", out var fm)
            && tc.GetString() is { Length: > 0 } cellName
            && fm.GetString() is { Length: > 0 } formula)
        {
            wb.SetCell(cellName, formula);
            touched.Add(cellName.Trim().ToUpperInvariant());
        }

        return touched;
    }

    private static async Task WriteAtomicallyAsync(string targetPath, byte[] bytes, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = $"{targetPath}.tmp.{Guid.NewGuid():N}";
        await File.WriteAllBytesAsync(tmpPath, bytes, ct);
        File.Move(tmpPath, targetPath, overwrite: true);
    }

    private async Task NotifyWindowOpenAsync(BrainId brain, string path, CancellationToken ct)
    {
        if (bridgeHub is not null && bridgeHub.HasActiveSession(brain, "gridcraft"))
        {
            await bridgeHub.NotifyReloadAsync(brain, "gridcraft", path, ct);
        }

        if (signalSink is not null)
        {
            await signalSink.PublishAsync(
                new NeuronId(brain, IArtCraftStudio.TypeName, "gridcraft"),
                new WindowOpenRequested("gridcraft", path, PopOut: true),
                ephemeral: true,
                ct);
        }
    }
}
