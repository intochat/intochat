using System.Diagnostics;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft.Backends;

/// <summary>
/// Out-of-process invocation request for GPL-3.0 aggregate 3D engines (<c>sculta</c> and <c>blender</c>).
/// Zero GPL code is ever linked into the MIT IntoChat OS process; all interaction crosses process/stdio boundaries.
/// </summary>
public sealed record Process3dInvocation(
    string BinaryPath,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    string? StandardInput = null,
    IReadOnlyDictionary<string, string>? Environment = null);

public sealed record Process3dOutput(
    int ExitCode,
    string StandardOutput,
    string StandardError);

/// <summary>Injectable out-of-process command runner for 3D engines (<c>sculta</c>, <c>blender</c>).</summary>
public interface IProcess3dCommandRunner
{
    Task<Process3dOutput> RunAsync(Process3dInvocation invocation, CancellationToken ct = default);
}

/// <summary>
/// Hexagonal observer port notified whenever a 3D backend exports or updates a <c>.glb</c> or preview artifact
/// so Workspace SSE (<c>StudioDocumentEventHub</c>) can live-reload <c>SolidCraft</c> viewports without violating DB0053.
/// </summary>
public interface IStudio3dDocumentSink
{
    void OnDocumentExported(string brain, string studioId, string documentPath, string? revision = null);
}

/// <summary>
/// Descriptor for an isolated Bare-Metal Wayland <c>DMA-BUF</c> application compartment
/// (e.g., interactive <c>app.blender</c> running with <c>--unshare-net</c> over <c>/run/intochat/wayland-&lt;windowId&gt;.sock</c>).
/// </summary>
public sealed record WaylandCompartmentSpec(
    string AppId,
    string WindowId,
    string BinaryPath,
    string WaylandSocketPath,
    string WorkspaceMountPath,
    IReadOnlyList<string> SandboxFlags,
    IReadOnlyList<string> LaunchArguments,
    IReadOnlyDictionary<string, string> Environment);

/// <summary>Hexagonal port for out-of-process 3D modeling, B-rep CAD, and Cycles rendering backends.</summary>
public interface IStudio3dBackend
{
    string BackendId { get; }

    Task<ArtCraftSession> OpenSessionAsync(BrainId brainId, string webPath, CancellationToken ct = default);

    Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct = default);

    Task<ToolResult> RunToolAsync(
        BrainId brainId,
        string workspaceMountRoot,
        string toolName,
        string argsJson,
        CancellationToken ct = default);

    Task<StudioEditResult> EditAndExportGlbAsync(
        BrainId brainId,
        string workspaceMountRoot,
        string documentPath,
        string commandId,
        string paramsJson,
        string? outputPath = null,
        CancellationToken ct = default);
}

/// <summary>Default OS process runner executing out-of-process 3D CLI / stdio MCP binaries.</summary>
public sealed class OsProcess3dCommandRunner : IProcess3dCommandRunner
{
    public static OsProcess3dCommandRunner Instance { get; } = new();

    public async Task<Process3dOutput> RunAsync(Process3dInvocation invocation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentException.ThrowIfNullOrWhiteSpace(invocation.BinaryPath);

        var startInfo = new ProcessStartInfo(invocation.BinaryPath)
        {
            RedirectStandardInput = invocation.StandardInput is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (!string.IsNullOrWhiteSpace(invocation.WorkingDirectory) && Directory.Exists(invocation.WorkingDirectory))
        {
            startInfo.WorkingDirectory = invocation.WorkingDirectory;
        }

        foreach (var arg in invocation.Arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        if (invocation.Environment is not null)
        {
            foreach (var (key, value) in invocation.Environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        if (invocation.StandardInput is not null)
        {
            await process.StandardInput.WriteAsync(invocation.StandardInput.AsMemory(), ct).ConfigureAwait(false);
            process.StandardInput.Close();
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);

        return new Process3dOutput(
            process.ExitCode,
            await stdoutTask.ConfigureAwait(false),
            await stderrTask.ConfigureAwait(false));
    }
}
