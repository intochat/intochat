using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft;

internal sealed class NativeGridCraftEngine
{
    public const string NativeMcpKeySuffix = "native/gridcraft";

    private readonly ConcurrentDictionary<string, GridWorkbook> _openByBrain = new(StringComparer.Ordinal);

    public static IReadOnlyList<ToolDescriptor> BuiltInTools { get; } =
    [
        new("open_workbook", "Open Workbook", "Open or create a .xlsx or .csv workbook.", """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}""", true),
        new("read_sheet", "Read Sheet", "Read sheet names and evaluated cell values.", """{"type":"object","properties":{"path":{"type":"string"},"sheet":{"type":"string"}}}""", true),
        new("set_cell", "Set Cell", "Set a cell value on a sheet.", """{"type":"object","properties":{"path":{"type":"string"},"sheet":{"type":"string"},"cell":{"type":"string"},"value":{"type":"string"}},"required":["cell","value"]}""", false),
        new("set_formula", "Set Formula", "Set and evaluate an Excel formula (SUM, AVERAGE, MIN, MAX, COUNT, IF, SUMIF, SUMIFS).", """{"type":"object","properties":{"path":{"type":"string"},"sheet":{"type":"string"},"cell":{"type":"string"},"formula":{"type":"string"}},"required":["cell","formula"]}""", false),
        new("execute_command", "Execute Command", "Execute a structured GridCraft workbook command.", """{"type":"object","properties":{"command_id":{"type":"string"},"path":{"type":"string"},"params":{"type":"object"}},"required":["command_id"]}""", false),
        new("save_workbook", "Save Workbook", "Save the active workbook to .xlsx or .csv.", """{"type":"object","properties":{"path":{"type":"string"},"output_path":{"type":"string"}}}""", false),
    ];

    public ToolResult ExecuteTool(BrainId brain, string workspaceMountRoot, string toolName, string argsJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
            var root = doc.RootElement;
            return toolName.Trim().ToLowerInvariant() switch
            {
                "open_workbook" => OpenWorkbook(brain, workspaceMountRoot, root),
                "read_sheet" => ReadSheet(brain, workspaceMountRoot, root),
                "set_cell" => SetCell(brain, workspaceMountRoot, root),
                "set_formula" => SetFormula(brain, workspaceMountRoot, root),
                "execute_command" => ExecuteCommand(brain, workspaceMountRoot, root),
                "save_workbook" => SaveWorkbook(brain, workspaceMountRoot, root),
                _ => new ToolResult(true, $"Unknown GridCraft tool '{toolName}'.", []),
            };
        }
        catch (Exception ex)
        {
            return new ToolResult(true, $"GridCraft error: {ex.Message}", []);
        }
    }

    private ToolResult OpenWorkbook(BrainId brain, string workspaceMountRoot, JsonElement root)
    {
        var path = ResolvePath(brain, workspaceMountRoot, ReadString(root, "path"));
        var wb = GridWorkbook.LoadOrCreate(path);
        _openByBrain[brain.Value] = wb;
        return OkJson(new JsonObject
        {
            ["path"] = wb.Path,
            ["sheets"] = new JsonArray([.. wb.Sheets.Select(static s => JsonValue.Create(s.Name))]),
        });
    }

    private ToolResult ReadSheet(BrainId brain, string workspaceMountRoot, JsonElement root)
    {
        var wb = ResolveWorkbook(brain, workspaceMountRoot, ReadString(root, "path"));
        var sheet = wb.GetOrAddSheet(ReadString(root, "sheet"));
        var cellsObj = new JsonObject();
        foreach (var (cellRef, cell) in sheet.Cells.OrderBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var entry = new JsonObject { ["value"] = GridCraftFormulaEvaluator.EvaluateCell(sheet, cellRef) };
            if (!string.IsNullOrWhiteSpace(cell.Formula)) { entry["formula"] = cell.Formula; }
            cellsObj[cellRef] = entry;
        }
        return OkJson(new JsonObject
        {
            ["path"] = wb.Path,
            ["sheet"] = sheet.Name,
            ["sheets"] = new JsonArray([.. wb.Sheets.Select(static s => JsonValue.Create(s.Name))]),
            ["cells"] = cellsObj,
        });
    }

    private ToolResult SetCell(BrainId brain, string workspaceMountRoot, JsonElement root)
    {
        var wb = ResolveWorkbook(brain, workspaceMountRoot, ReadString(root, "path"));
        var sheet = wb.GetOrAddSheet(ReadString(root, "sheet"));
        var cellRef = GridSheet.NormalizeRef(ReadRequired(root, "cell"));
        var raw = ReadValueAsString(root, "value");
        var cell = sheet.GetOrCreate(cellRef);
        cell.Formula = null;
        cell.RawValue = raw;
        cell.IsNumber = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        return OkJson(new JsonObject { ["sheet"] = sheet.Name, ["cell"] = cellRef, ["value"] = raw });
    }

    private ToolResult SetFormula(BrainId brain, string workspaceMountRoot, JsonElement root)
    {
        var wb = ResolveWorkbook(brain, workspaceMountRoot, ReadString(root, "path"));
        var sheet = wb.GetOrAddSheet(ReadString(root, "sheet"));
        var cellRef = GridSheet.NormalizeRef(ReadRequired(root, "cell"));
        var formula = ReadRequired(root, "formula").Trim();
        var cell = sheet.GetOrCreate(cellRef);
        cell.Formula = formula.StartsWith('=') ? formula : $"={formula}";
        var evaluated = GridCraftFormulaEvaluator.EvaluateCell(sheet, cellRef);
        cell.RawValue = evaluated;
        cell.IsNumber = double.TryParse(evaluated, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        return OkJson(new JsonObject { ["sheet"] = sheet.Name, ["cell"] = cellRef, ["formula"] = cell.Formula, ["value"] = evaluated });
    }

    private ToolResult ExecuteCommand(BrainId brain, string workspaceMountRoot, JsonElement root)
    {
        var commandId = ReadRequired(root, "command_id").Trim().ToLowerInvariant();
        var args = root.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Object ? p : root;
        return commandId switch
        {
            "set_cell" or "cell.set" => SetCell(brain, workspaceMountRoot, args),
            "set_formula" or "formula.set" => SetFormula(brain, workspaceMountRoot, args),
            "read_sheet" or "sheet.read" => ReadSheet(brain, workspaceMountRoot, args),
            "save_workbook" or "workbook.save" => SaveWorkbook(brain, workspaceMountRoot, args),
            "add_sheet" or "sheet.add" => AddSheet(brain, workspaceMountRoot, args),
            _ => new ToolResult(true, $"Unsupported GridCraft command '{commandId}'.", []),
        };
    }

    private ToolResult AddSheet(BrainId brain, string workspaceMountRoot, JsonElement root)
    {
        var wb = ResolveWorkbook(brain, workspaceMountRoot, ReadString(root, "path"));
        var sheet = wb.GetOrAddSheet(ReadRequired(root, "sheet"));
        return OkJson(new JsonObject { ["sheet"] = sheet.Name, ["sheets"] = new JsonArray([.. wb.Sheets.Select(static s => JsonValue.Create(s.Name))]) });
    }

    private ToolResult SaveWorkbook(BrainId brain, string workspaceMountRoot, JsonElement root)
    {
        var wb = ResolveWorkbook(brain, workspaceMountRoot, ReadString(root, "path"));
        var outRaw = ReadString(root, "output_path") ?? ReadString(root, "path") ?? wb.Path;
        var outPath = ResolvePath(brain, workspaceMountRoot, outRaw);
        wb.Save(outPath);
        wb.Path = outPath;
        return OkJson(new JsonObject { ["saved"] = true, ["path"] = outPath });
    }

    private GridWorkbook ResolveWorkbook(BrainId brain, string workspaceMountRoot, string? rawPath)
    {
        if (!string.IsNullOrWhiteSpace(rawPath))
        {
            var path = ResolvePath(brain, workspaceMountRoot, rawPath);
            var wb = GridWorkbook.LoadOrCreate(path);
            _openByBrain[brain.Value] = wb;
            return wb;
        }
        if (_openByBrain.TryGetValue(brain.Value, out var open)) { return open; }
        var defaultPath = Path.Combine(FigCraftPathResolver.ResolveLocalStagingRoot(brain, workspaceMountRoot), "workbook.xlsx");
        var created = GridWorkbook.LoadOrCreate(defaultPath);
        _openByBrain[brain.Value] = created;
        return created;
    }

    private static string ResolvePath(BrainId brain, string workspaceMountRoot, string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return Path.Combine(FigCraftPathResolver.ResolveLocalStagingRoot(brain, workspaceMountRoot), "workbook.xlsx");
        }
        var trimmed = rawPath.Trim();
        var forward = trimmed.Replace('\\', '/');
        if (forward.StartsWith("/work/", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(FigCraftPathResolver.ResolveLocalStagingRoot(brain, workspaceMountRoot), forward[6..].Replace('/', Path.DirectorySeparatorChar));
        }
        return Path.IsPathRooted(trimmed)
            ? Path.GetFullPath(trimmed)
            : Path.Combine(FigCraftPathResolver.ResolveLocalStagingRoot(brain, workspaceMountRoot), trimmed);
    }

    private static string? ReadString(JsonElement root, string name)
        => root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static string ReadRequired(JsonElement root, string name)
        => ReadString(root, name) ?? throw new ArgumentException($"Missing required argument '{name}'.");

    private static string ReadValueAsString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el)) { throw new ArgumentException($"Missing required argument '{name}'."); }
        return el.ValueKind == JsonValueKind.String ? el.GetString() ?? string.Empty : el.GetRawText();
    }

    private static ToolResult OkJson(JsonObject obj) => new(false, obj.ToJsonString(), []);
}

internal sealed class NativeGridCraftBackend(
    BrainId brainId,
    StudioId studio,
    ArtCraftAppDescriptor descriptor,
    string webPath,
    string workspaceMountRoot,
    NativeGridCraftEngine engine) : IStudioBackend
{
    public Task<ArtCraftSession> OpenAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new ArtCraftSession(studio.Value, descriptor.Title, $"{brainId.Value}/{NativeGridCraftEngine.NativeMcpKeySuffix}", webPath));
    }

    public Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(NativeGridCraftEngine.BuiltInTools);
    }

    public Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(engine.ExecuteTool(brainId, workspaceMountRoot, toolName, argsJson));
    }

    public Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var openRes = engine.ExecuteTool(brainId, workspaceMountRoot, "open_workbook", new JsonObject { ["path"] = edit.DocumentPath }.ToJsonString());
        if (openRes.IsError) { throw new InvalidOperationException(openRes.Text); }
        var cmdArgs = new JsonObject { ["command_id"] = edit.CommandId, ["path"] = edit.DocumentPath, ["params"] = JsonNode.Parse(edit.ParamsJson) };
        var cmdRes = engine.ExecuteTool(brainId, workspaceMountRoot, "execute_command", cmdArgs.ToJsonString());
        if (cmdRes.IsError) { throw new InvalidOperationException(cmdRes.Text); }
        var outPath = string.IsNullOrWhiteSpace(edit.OutputPath)
            ? $"/work/{Path.GetFileNameWithoutExtension(edit.DocumentPath)}.edited.{descriptor.OutputFormat}"
            : edit.OutputPath;
        var saveRes = engine.ExecuteTool(brainId, workspaceMountRoot, "save_workbook", new JsonObject { ["output_path"] = outPath }.ToJsonString());
        if (saveRes.IsError) { throw new InvalidOperationException(saveRes.Text); }
        return Task.FromResult(new StudioEditResult(studio.Value, edit.CommandId, edit.DocumentPath, outPath, string.Empty));
    }
}
