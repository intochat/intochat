using System.Diagnostics;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft.Backends;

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

public interface IProcess3dCommandRunner
{
    Task<Process3dOutput> RunAsync(Process3dInvocation invocation, CancellationToken ct = default);
}

public interface IStudio3dDocumentSink
{
    void OnDocumentExported(string brain, string studioId, string documentPath, string? revision = null);
}

public sealed record WaylandCompartmentSpec(
    string AppId,
    string WindowId,
    string BinaryPath,
    string WaylandSocketPath,
    string WorkspaceMountPath,
    IReadOnlyList<string> SandboxFlags,
    IReadOnlyList<string> LaunchArguments,
    IReadOnlyDictionary<string, string> Environment);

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

public sealed class OsProcess3dCommandRunner : IProcess3dCommandRunner
{
    public static OsProcess3dCommandRunner Instance { get; } = new();

    public async Task<Process3dOutput> RunAsync(Process3dInvocation invocation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentException.ThrowIfNullOrWhiteSpace(invocation.BinaryPath);
        using var process = new Process { StartInfo = BuildStartInfo(invocation) };
        process.Start();
        if (invocation.StandardInput is not null)
        {
            await process.StandardInput.WriteAsync(invocation.StandardInput.AsMemory(), ct).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        return new Process3dOutput(process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    private static ProcessStartInfo BuildStartInfo(Process3dInvocation invocation)
    {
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
        foreach (var arg in invocation.Arguments) { startInfo.ArgumentList.Add(arg); }
        if (invocation.Environment is not null)
        {
            foreach (var (key, value) in invocation.Environment) { startInfo.Environment[key] = value; }
        }
        return startInfo;
    }
}
