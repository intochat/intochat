using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft.Backends;

public sealed class BlenderCompartmentBackend(
    IProcess3dCommandRunner? runner = null,
    IStudio3dDocumentSink? documentSink = null,
    string binaryPath = "blender",
    TimeProvider? timeProvider = null) : IStudio3dBackend
{
    public const string Id = "blender";
    public const string NativeMcpKeySuffix = "mcp/blender";

    private readonly IProcess3dCommandRunner _runner = runner ?? OsProcess3dCommandRunner.Instance;
    private readonly string _binaryPath = string.IsNullOrWhiteSpace(binaryPath) ? "blender" : binaryPath.Trim();
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

    public static IReadOnlyList<ToolDescriptor> BuiltInTools { get; } =
    [
        new("blender_export_glb", "Export glTF 2.0 (.glb)",
            "Convert or subdivide a .blend / 3D scene in headless Blender (--background) and export a Draco glTF 2.0 (.glb) asset.",
            """{"type":"object","properties":{"path":{"type":"string"},"outputPath":{"type":"string"},"subdivisionLevels":{"type":"integer"}},"required":["path"]}""", ReadOnly: false),
        new("blender_render_cycles", "Render Cycles Preview",
            "Render a path-traced Cycles / EEVEE still frame in headless Blender (--background).",
            """{"type":"object","properties":{"path":{"type":"string"},"outputPath":{"type":"string"},"samples":{"type":"integer"}},"required":["path"]}""", ReadOnly: false),
    ];

    public string BackendId => Id;

    public WaylandCompartmentSpec BuildInteractiveCompartmentSpec(string windowId, string workspaceMountPath, string? blendDocumentPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(windowId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceMountPath);
        var safeWindowId = SanitizeWindowToken(windowId);
        var socketPath = $"/run/intochat/wayland-{safeWindowId}.sock";
        string[] sandboxFlags = ["--unshare-all", "--unshare-net", "--cap-drop=ALL", "--die-with-parent", "--dev-bind-try", "/dev/dri", "/dev/dri", "--bind", workspaceMountPath, "/work", "--ro-bind", socketPath, socketPath];
        var launchArgs = new List<string>();
        if (!string.IsNullOrWhiteSpace(blendDocumentPath)) { launchArgs.Add(ArtCraftWorkspaceMount.ToStoredPath(blendDocumentPath)); }
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WAYLAND_DISPLAY"] = socketPath,
            ["XDG_RUNTIME_DIR"] = "/run/intochat",
            ["BLENDER_USER_SCRIPTS"] = "/work/.blender/scripts",
        };
        return new WaylandCompartmentSpec("blender", safeWindowId, _binaryPath, socketPath, workspaceMountPath, sandboxFlags, launchArgs, env);
    }

    public Task<ArtCraftSession> OpenSessionAsync(BrainId brainId, string webPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new ArtCraftSession("blender", "Blender", $"{brainId.Value}/{NativeMcpKeySuffix}", string.IsNullOrWhiteSpace(webPath) ? "/artcraft/solidcraft/index.html" : webPath));
    }

    public Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(BuiltInTools);
    }

    public async Task<ToolResult> RunToolAsync(BrainId brainId, string workspaceMountRoot, string toolName, string argsJson, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var cleanArgs = string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson.Trim();
        if (string.Equals(toolName, "blender_render_cycles", StringComparison.OrdinalIgnoreCase))
        {
            return await RenderCyclesAsync(brainId, workspaceMountRoot, cleanArgs, ct).ConfigureAwait(false);
        }
        var (inDoc, outGlb, _) = ParseRenderArgs(cleanArgs, defaultOut: "/work/scene.export.glb");
        var edit = await EditAndExportGlbAsync(brainId, workspaceMountRoot, inDoc, toolName, cleanArgs, outGlb, ct).ConfigureAwait(false);
        return new ToolResult(false, $"Blender exported glTF 2.0 scene to {edit.OutputDocument}.", []);
    }

    public async Task<StudioEditResult> EditAndExportGlbAsync(
        BrainId brainId,
        string workspaceMountRoot,
        string documentPath,
        string commandId,
        string paramsJson,
        string? outputPath = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);
        var storedInput = ArtCraftWorkspaceMount.ToStoredPath(documentPath);
        var storedOutput = string.IsNullOrWhiteSpace(outputPath) ? $"/work/{Path.GetFileNameWithoutExtension(storedInput)}.optimized.glb" : ArtCraftWorkspaceMount.ToStoredPath(outputPath);
        var args = BuildGlbExportArgs(brainId, workspaceMountRoot, storedInput, storedOutput, TryExtractSubdivisionLevels(paramsJson));
        var output = await _runner.RunAsync(new Process3dInvocation(_binaryPath, args, WorkingDirectory: workspaceMountRoot), ct).ConfigureAwait(false);
        if (output.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(output.StandardError) ? output.StandardOutput : output.StandardError;
            throw new InvalidOperationException($"Blender headless command '{commandId}' failed (exit {output.ExitCode}): {detail.Trim()}");
        }
        documentSink?.OnDocumentExported(brainId.Value, "solidcraft", storedOutput, _clock.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
        return new StudioEditResult("solidcraft", commandId.Trim(), storedInput, storedOutput, string.Empty);
    }

    private async Task<ToolResult> RenderCyclesAsync(BrainId brainId, string workspaceMountRoot, string cleanArgs, CancellationToken ct)
    {
        var (blendPath, renderOut, samples) = ParseRenderArgs(cleanArgs);
        var storedInput = ArtCraftWorkspaceMount.ToStoredPath(blendPath);
        var storedOutput = ArtCraftWorkspaceMount.ToStoredPath(renderOut);
        var hostInput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedInput, workspaceMountRoot);
        var hostOutput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedOutput, workspaceMountRoot);
        var expr = $"import bpy; bpy.context.scene.cycles.samples = {samples}; bpy.context.scene.render.filepath = r'{EscapePythonString(hostOutput)}'; bpy.ops.render.render(write_still=True)";
        var run = await _runner.RunAsync(new Process3dInvocation(_binaryPath, ["--background", "--factory-startup", hostInput, "--engine", "CYCLES", "--python-expr", expr], WorkingDirectory: workspaceMountRoot), ct).ConfigureAwait(false);
        if (run.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(run.StandardError) ? run.StandardOutput : run.StandardError;
            return new ToolResult(true, $"Blender Cycles render failed (exit {run.ExitCode}): {err.Trim()}", []);
        }
        documentSink?.OnDocumentExported(brainId.Value, "photocraft", storedOutput);
        return new ToolResult(false, $"Rendered Cycles frame to {storedOutput} ({samples} samples).", []);
    }

    private static List<string> BuildGlbExportArgs(BrainId brainId, string workspaceMountRoot, string storedInput, string storedOutput, int subdivLevels)
    {
        var hostInput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedInput, workspaceMountRoot);
        var hostOutput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedOutput, workspaceMountRoot);
        var pythonExpr = subdivLevels > 0
            ? $"import bpy; [o.modifiers.new('Subdiv','SUBSURF') for o in bpy.data.objects if o.type=='MESH']; bpy.ops.export_scene.gltf(filepath=r'{EscapePythonString(hostOutput)}', export_format='GLB')"
            : $"import bpy; bpy.ops.export_scene.gltf(filepath=r'{EscapePythonString(hostOutput)}', export_format='GLB')";
        var args = new List<string> { "--background", "--factory-startup" };
        if (storedInput.EndsWith(".blend", StringComparison.OrdinalIgnoreCase)) { args.Add(hostInput); }
        args.Add("--python-expr");
        args.Add(pythonExpr);
        return args;
    }

    private static (string Input, string Output, int Samples) ParseRenderArgs(string argsJson, string defaultOut = "/work/render.cycles.png")
    {
        var input = "/work/scene.blend";
        var output = defaultOut;
        var samples = 64;
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (doc.RootElement.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String) { input = p.GetString() ?? input; }
            if (doc.RootElement.TryGetProperty("outputPath", out var o) && o.ValueKind == JsonValueKind.String) { output = o.GetString() ?? output; }
            if (doc.RootElement.TryGetProperty("samples", out var s) && s.TryGetInt32(out var parsedSamples)) { samples = Math.Clamp(parsedSamples, 1, 4096); }
        }
        catch (JsonException) { return (input, output, samples); }
        return (input, output, samples);
    }

    private static int TryExtractSubdivisionLevels(string? paramsJson)
    {
        if (string.IsNullOrWhiteSpace(paramsJson)) { return 0; }
        try
        {
            using var doc = JsonDocument.Parse(paramsJson);
            if (doc.RootElement.TryGetProperty("subdivisionLevels", out var prop) && prop.TryGetInt32(out var levels)) { return Math.Clamp(levels, 0, 6); }
        }
        catch (JsonException) { return 0; }
        return 0;
    }

    private static string EscapePythonString(string path)
        => path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    private static string SanitizeWindowToken(string raw)
    {
        Span<char> buf = stackalloc char[Math.Min(48, raw.Length)];
        var len = 0;
        foreach (var ch in raw.Trim())
        {
            if (len >= buf.Length) { break; }
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_') { buf[len++] = char.ToLowerInvariant(ch); }
        }
        return len == 0 ? "default" : new string(buf[..len]);
    }
}
