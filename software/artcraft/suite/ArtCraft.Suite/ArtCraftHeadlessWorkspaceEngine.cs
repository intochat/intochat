using System.Text;
using System.Text.Json;

namespace ArtCraft.Suite;

public sealed class ArtCraftHeadlessWorkspaceEngine(string? rootOverride = null, TimeProvider? clock = null) : IArtCraftWorkspaceEngine
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly string _rootDirectory = ResolveRootDirectory(rootOverride);

    public string GetStateFilePath(string brainId, string studioId)
    {
        var safeBrain = SanitizeSegment(brainId, "owner");
        var safeStudio = SanitizeSegment(ArtCraftCatalog.NormalizeAppId(studioId), "artcraft");
        return Path.Combine(_rootDirectory, safeBrain, $"{safeStudio}.state.json");
    }

    public async Task<string> ReadStateJsonAsync(
        string brainId,
        string studioId,
        string? workspacePath = null,
        CancellationToken ct = default)
    {
        var descriptor = ArtCraftCatalog.Get(studioId);
        var state = await LoadOrCreateAsync(brainId, descriptor, workspacePath, ct);
        return JsonSerializer.Serialize(state, ArtCraftStudioJsonContext.Default.ArtCraftStudioStateDocument);
    }

    public async Task<ArtCraftToolExecutionResult> ExecuteToolAsync(
        string brainId,
        string studioId,
        string tool,
        string paramsJson = "{}",
        CancellationToken ct = default)
    {
        var descriptor = ArtCraftCatalog.Get(studioId);
        var parameters = ParseParameters(paramsJson);
        var requestedPath = ReadString(parameters, "workspacePath") ?? ReadString(parameters, "path");
        var state = await LoadOrCreateAsync(brainId, descriptor, requestedPath, ct);

        var (summary, outputPath, data) = ApplyTool(descriptor, tool, parameters, state);
        var now = _clock.GetUtcNow();
        state.History.Add(new ArtCraftStudioCommandRecord(tool, string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson, summary, now));
        if (state.History.Count > 50)
        {
            state.History.RemoveAt(0);
        }

        var updated = state with { Revision = state.Revision + 1, UpdatedAtUtc = now };
        await SaveAsync(brainId, descriptor.Id, updated, ct);
        return new ArtCraftToolExecutionResult(true, descriptor.Id, tool, updated.WorkspacePath, updated.Revision, summary, outputPath, data, now);
    }

    private (string Summary, string? OutputPath, Dictionary<string, string>? Data) ApplyTool(
        ArtCraftAppDescriptor descriptor,
        string tool,
        Dictionary<string, string> parameters,
        ArtCraftStudioStateDocument state)
        => descriptor.Id switch
        {
            "gridcraft" => ArtCraftGridFormulaEvaluator.ApplyTool(tool, parameters, state),
            "photocraft" => ApplyPhotoTool(descriptor, tool, parameters, state),
            "figcraft" => ApplyFigTool(descriptor, tool, parameters, state),
            "solidcraft" or "sculta" => Apply3DTool(descriptor, tool, parameters, state),
            _ => ArtCraftDomainHandlers.TryApply(descriptor, tool, parameters, state)
                ?? ApplyGenericTool(descriptor, tool, parameters, state),
        };

    private static (string, string?, Dictionary<string, string>?) ApplyPhotoTool(
        ArtCraftAppDescriptor descriptor,
        string tool,
        Dictionary<string, string> p,
        ArtCraftStudioStateDocument state)
    {
        if (string.Equals(tool, "layer.removeBackground", StringComparison.OrdinalIgnoreCase))
        {
            state.Metadata["backgroundRemoved"] = "true";
            if (!state.Layers.Contains("Subject Alpha Mask"))
            {
                state.Layers.Insert(0, "Subject Alpha Mask");
            }

            return ("Removed background and generated Subject Alpha Mask", descriptor.DefaultOutputDocument, new() { ["mask"] = "Subject Alpha Mask" });
        }

        if (string.Equals(tool, "layer.adjustLevels", StringComparison.OrdinalIgnoreCase))
        {
            var exposure = ReadString(p, "exposure") ?? "0.0";
            state.Metadata["levels.exposure"] = exposure;
            return ($"Adjusted levels (exposure={exposure})", descriptor.DefaultOutputDocument, new() { ["exposure"] = exposure });
        }

        var layerName = ReadString(p, "name") ?? $"Layer {state.Layers.Count + 1}";
        state.Layers.Insert(0, layerName);
        return ($"Added layer '{layerName}'", null, new() { ["layer"] = layerName });
    }

    private static (string, string?, Dictionary<string, string>?) ApplyFigTool(
        ArtCraftAppDescriptor descriptor,
        string tool,
        Dictionary<string, string> p,
        ArtCraftStudioStateDocument state)
    {
        if (string.Equals(tool, "frame.addComponent", StringComparison.OrdinalIgnoreCase))
        {
            var name = ReadString(p, "name") ?? $"Component {state.Layers.Count + 1}";
            state.Layers.Add($"Component · {name}");
            return ($"Added component '{name}'", null, new() { ["component"] = name });
        }

        state.Metadata["tokensFormat"] = ReadString(p, "format") ?? "w3c-dtcg";
        return ("Exported W3C design tokens", descriptor.DefaultOutputDocument, new() { ["format"] = state.Metadata["tokensFormat"], ["output"] = descriptor.DefaultOutputDocument });
    }

    private static (string, string?, Dictionary<string, string>?) Apply3DTool(
        ArtCraftAppDescriptor descriptor,
        string tool,
        Dictionary<string, string> p,
        ArtCraftStudioStateDocument state)
    {
        var primitive = ReadString(p, "primitive") ?? "mesh";
        var output = ReadString(p, "output") ?? descriptor.DefaultOutputDocument;
        state.Metadata["last3dOp"] = tool;
        state.Metadata["primitive"] = primitive;
        state.Metadata["lastGlb"] = output;
        return ($"Executed {tool} ({primitive}) -> {output}", output, new() { ["primitive"] = primitive, ["output"] = output });
    }

    private static (string, string?, Dictionary<string, string>?) ApplyGenericTool(
        ArtCraftAppDescriptor descriptor,
        string tool,
        Dictionary<string, string> p,
        ArtCraftStudioStateDocument state)
    {
        state.Metadata["lastTool"] = tool;
        foreach (var (k, v) in p)
        {
            state.Metadata[$"param.{k}"] = v;
        }

        return ($"Executed {tool} on {descriptor.Title}", descriptor.DefaultOutputDocument, new() { ["studio"] = descriptor.Id, ["tool"] = tool });
    }

    private async Task<ArtCraftStudioStateDocument> LoadOrCreateAsync(
        string brainId,
        ArtCraftAppDescriptor descriptor,
        string? workspacePath,
        CancellationToken ct)
    {
        var path = GetStateFilePath(brainId, descriptor.Id);
        if (File.Exists(path))
        {
            var raw = await File.ReadAllTextAsync(path, Encoding.UTF8, ct);
            var existing = JsonSerializer.Deserialize(raw, ArtCraftStudioJsonContext.Default.ArtCraftStudioStateDocument);
            if (existing is not null)
            {
                return string.IsNullOrWhiteSpace(workspacePath) ? existing : existing with { WorkspacePath = workspacePath };
            }
        }

        return new ArtCraftStudioStateDocument(
            SanitizeSegment(brainId, "owner"),
            descriptor.Id,
            string.IsNullOrWhiteSpace(workspacePath) ? descriptor.DefaultDocument : workspacePath,
            0,
            _clock.GetUtcNow(),
            new(StringComparer.OrdinalIgnoreCase),
            new(StringComparer.OrdinalIgnoreCase),
            [.. descriptor.DefaultLayersOrTracks],
            new(StringComparer.OrdinalIgnoreCase),
            []);
    }

    private async Task SaveAsync(string brainId, string studioId, ArtCraftStudioStateDocument state, CancellationToken ct)
    {
        var path = GetStateFilePath(brainId, studioId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(state, ArtCraftStudioJsonContext.Default.ArtCraftStudioStateDocument);
        await File.WriteAllTextAsync(path, json, Encoding.UTF8, ct);
    }

    private static Dictionary<string, string> ParseParameters(string paramsJson)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(paramsJson))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(paramsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? string.Empty
                    : prop.Value.GetRawText();
            }
        }
        catch (JsonException)
        {
            // Fall back to empty parameter bag on malformed JSON.
        }

        return result;
    }

    private static string? ReadString(IReadOnlyDictionary<string, string> parameters, string key)
        => parameters.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val.Trim() : null;

    private static string ResolveRootDirectory(string? rootOverride)
    {
        var baseDir = !string.IsNullOrWhiteSpace(rootOverride)
            ? rootOverride
            : Environment.GetEnvironmentVariable("INTOCHAT_HOME")
              ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDir, "artcraft-work");
    }

    private static string SanitizeSegment(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var chars = raw.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        return chars.Length == 0 ? fallback : new string(chars);
    }
}
