using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Modules.AI.Models;

namespace IntoChat.Modules.AI.Agents;

public sealed record CliProcessRequest(
    AiProvider Provider,
    string ModelId,
    string Prompt,
    string? ExecutablePath = null,
    string? WorkingDirectory = null);

public sealed class CliProcessFailedException(int exitCode, string stderr)
    : Exception($"CLI exited with code {exitCode}: {stderr}")
{
    public int ExitCode { get; } = exitCode;
    public string Stderr { get; } = stderr;
}

public interface ICliProcessRunner
{
    IAsyncEnumerable<string> StreamAsync(CliProcessRequest request, CancellationToken ct = default);
}

public sealed class SystemCliProcessRunner : ICliProcessRunner
{
    private const int ChunkSize = 512;

    public static ProcessStartInfo BuildStartInfo(CliProcessRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var fileName = string.IsNullOrWhiteSpace(request.ExecutablePath) ? DefaultBinary(request.Provider) : request.ExecutablePath;
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (!string.IsNullOrWhiteSpace(request.WorkingDirectory)) { psi.WorkingDirectory = request.WorkingDirectory; }
        AddArguments(psi, request.Provider, request.ModelId);
        return psi;
    }

    public async IAsyncEnumerable<string> StreamAsync(CliProcessRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var process = new Process { StartInfo = BuildStartInfo(request) };
        if (!process.Start()) { throw new CliProcessFailedException(-1, $"Failed to start {process.StartInfo.FileName}."); }

        using var reg = ct.Register(static state => TryKillTree((Process)state!), process);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        await process.StandardInput.WriteAsync(request.Prompt.AsMemory(), ct);
        process.StandardInput.Close();

        var buffer = new char[ChunkSize];
        while (true)
        {
            var read = await process.StandardOutput.ReadAsync(buffer.AsMemory(), ct);
            if (read == 0) { break; }
            yield return new string(buffer, 0, read);
        }

        await process.WaitForExitAsync(ct);
        var stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new CliProcessFailedException(process.ExitCode, stderr.Trim());
        }
    }

    private static string DefaultBinary(AiProvider provider) => provider switch
    {
        AiProvider.GeminiCli => "gemini",
        AiProvider.ClaudeCli => "claude",
        AiProvider.CodexCli => "codex",
        AiProvider.Antigravity => "agy",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported CLI provider."),
    };

    private static void AddArguments(ProcessStartInfo psi, AiProvider provider, string modelId)
    {
        switch (provider)
        {
            case AiProvider.GeminiCli:
                psi.ArgumentList.Add("-m"); psi.ArgumentList.Add(modelId); psi.ArgumentList.Add("-p"); psi.ArgumentList.Add(string.Empty);
                break;
            case AiProvider.ClaudeCli:
                psi.ArgumentList.Add("-p"); psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(modelId);
                break;
            case AiProvider.CodexCli:
                psi.ArgumentList.Add("exec"); psi.ArgumentList.Add("--skip-git-repo-check"); psi.ArgumentList.Add("-m"); psi.ArgumentList.Add(modelId); psi.ArgumentList.Add("-");
                break;
            case AiProvider.Antigravity:
                psi.ArgumentList.Add("chat"); psi.ArgumentList.Add("-m"); psi.ArgumentList.Add(modelId);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported CLI provider.");
        }
    }

    private static void TryKillTree(Process process)
    {
        try { if (!process.HasExited) { process.Kill(entireProcessTree: true); } }
        catch { }
    }
}
