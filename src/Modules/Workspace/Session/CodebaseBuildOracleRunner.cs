using System.Diagnostics;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Session;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

internal sealed partial class CodebaseBuildOracleRunner(
    ILogger? logger,
    Func<string, string, string, double, string?, CancellationToken, Task<DecisionOutcomeResult>> recordTurnOutcome,
    Func<IResonanceField?> getResonance)
{
    [GeneratedRegex(@"\b(?:error|warning)\s+((?:CS|DB|IL|CA|SYSLIB|ORLEANS)\d{4})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CompilerDiagnosticRegex();

    public async Task<CodebaseBuildOracleReport> VerifyAsync(
        CodebaseSessionInfo state, CodebaseSessionPorts ports, string? targetProjectOrSolution, string? turnId, CancellationToken ct)
    {
        var repoRoot = state.WorktreePath ?? state.Repository;
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
        {
            return new CodebaseBuildOracleReport(false, -1, [], string.Empty, "No open repository in CodebaseSession.", null);
        }
        var diffText = await ReadOptionalDiffAsync(ports, repoRoot, ct).ConfigureAwait(false);
        var target = !string.IsNullOrWhiteSpace(targetProjectOrSolution)
            ? targetProjectOrSolution.Trim()
            : (!string.IsNullOrWhiteSpace(state.SolutionPath) ? state.SolutionPath! : ".");
        var (exitCode, combinedOutput) = await ExecuteBuildAsync(ports, repoRoot, target, ct).ConfigureAwait(false);
        var diagCodes = ExtractCompilerDiagnosticCodes(combinedOutput);
        var succeeded = exitCode == 0;
        var diffSummary = string.IsNullOrWhiteSpace(diffText) ? (state.Selection?.Describe() ?? target) : (diffText.Length <= 800 ? diffText : diffText[..800]);
        var excerpt = combinedOutput.Length <= 1200 ? combinedOutput : combinedOutput[..1200];
        var action = ClassifyOracleAction(succeeded, diagCodes);
        var contextPayload = succeeded ? $"Verified clean build ({target}): {diffSummary}" : $"Compiler oracle failed ({string.Join(",", diagCodes)}): {diffSummary}";
        var outcome = await recordTurnOutcome("intochat/codebase-guardian", contextPayload, action, succeeded ? 1.0 : -1.0, turnId, ct).ConfigureAwait(false);
        if (!succeeded && diagCodes.Length > 0) { await InhibitDiagnosticsAsync(diagCodes, state.Selection?.Path, target, ct).ConfigureAwait(false); }
        return new CodebaseBuildOracleReport(succeeded, exitCode, diagCodes, diffSummary, excerpt, outcome);
    }

    private async Task<string> ReadOptionalDiffAsync(CodebaseSessionPorts ports, string repoRoot, CancellationToken ct)
    {
        if (ports.SourceControl is not { } vcs) { return string.Empty; }
        try { return await vcs.ReadDiffAsync(repoRoot, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "ISourceControlEntity diff read skipped during build oracle.");
            return string.Empty;
        }
    }

    private static async Task<(int ExitCode, string Output)> ExecuteBuildAsync(
        CodebaseSessionPorts ports, string repoRoot, string target, CancellationToken ct)
    {
        string[] buildArgs = ["build", target, "-c", "Release", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"];
        if (ports.Workbench is { } workbench)
        {
            var res = await workbench.RunCommand("dotnet", buildArgs, timeoutSeconds: 95, ct: ct).ConfigureAwait(false);
            return (res.ExitCode, string.Concat(res.Stdout, "\n", res.Stderr).Trim());
        }
        return await RunLocalBuildProcessAsync(repoRoot, buildArgs, ct).ConfigureAwait(false);
    }

    private async Task InhibitDiagnosticsAsync(string[] diagCodes, string? selectionPath, string target, CancellationToken ct)
    {
        if (getResonance() is not { } resonance) { return; }
        var retired = diagCodes.Select(static c => $"diag:{c.ToLowerInvariant()}").ToList();
        if (!string.IsNullOrWhiteSpace(selectionPath)) { retired.Add($"ref:{selectionPath.Replace('\\', '/')}"); }
        _ = await resonance.Inhibit(
            new KnotInhibition($"ctx:build-fail:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}", [.. retired], -1.0f,
                $"Build oracle failed with [{string.Join(", ", diagCodes)}] on {target}."), ct).ConfigureAwait(false);
    }

    public static async Task<(int ExitCode, string Output)> RunLocalBuildProcessAsync(string workingDirectory, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["CodeGraphRefresh"] = "false";
        foreach (var arg in args) { psi.ArgumentList.Add(arg); }
        using var proc = Process.Start(psi);
        if (proc is null) { return (-1, "Failed to start dotnet build process."); }
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return (proc.ExitCode, string.Concat(await stdoutTask.ConfigureAwait(false), "\n", await stderrTask.ConfigureAwait(false)).Trim());
    }

    public static string[] ExtractCompilerDiagnosticCodes(string buildOutput)
    {
        if (string.IsNullOrWhiteSpace(buildOutput)) { return []; }
        var codes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in CompilerDiagnosticRegex().Matches(buildOutput)) { codes.Add(m.Groups[1].Value.ToUpperInvariant()); }
        return [.. codes];
    }

    public static string ClassifyOracleAction(bool succeeded, string[] diagCodes)
    {
        if (succeeded) { return "approve-clean-ddd-csharp"; }
        if (diagCodes.Any(static c => c is "DB0050" or "DB0053" || c.StartsWith("ORLEANS", StringComparison.OrdinalIgnoreCase))) { return "reject-db0050-or-grain-hazard"; }
        if (diagCodes.Any(static c => c is "IL2026" or "IL3050" or "IL2070" or "IL2075")) { return "reject-aot-reflection-hazard"; }
        return "reject-swallow-catch";
    }

    public static string? ResolveDefaultWorkspaceRoot(IConfiguration? cfg)
    {
        var configured = cfg?["IntoChatOS:Repositories:os"];
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)) { return Path.GetFullPath(configured); }
        var current = Directory.GetCurrentDirectory();
        for (var dir = new DirectoryInfo(current); dir is not null; dir = dir.Parent)
        {
            var gitPath = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(gitPath) || File.Exists(gitPath)) { return dir.FullName; }
        }
        return Directory.Exists(current) ? current : null;
    }

    public static string SanitizeFeedbackToken(string raw)
    {
        var chars = raw.ToLowerInvariant().Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var clean = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? "feedback" : (clean.Length <= 32 ? clean : clean[..32].TrimEnd('-'));
    }
}
