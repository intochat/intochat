using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Caching;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed partial class InoWorkbenchNeuron
{
    [GeneratedRegex(@"^(?<indent>\s*)(?:abstract\s+|sealed\s+|base\s+|final\s+|interface\s+|mixin\s+)*(?<kind>class|mixin|enum|extension|typedef)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex DartTypeRegex();

    [GeneratedRegex(@"^\s*(?:@override\s+)?(?:static\s+)?(?:Future<[^>]+>|Stream<[^>]+>|Widget|[A-Za-z_][A-Za-z0-9_<>,?]*)\s+(?<name>[a-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex DartMethodRegex();


    public async Task<DevBoxRoslynEditResult> RoslynApplyEdits(
        DevBoxRoslynEdit[] edits,
        string worktreeId,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentNullException.ThrowIfNull(edits);
        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: true);
        var resp = await localExecutor.ExecuteAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                "ino-wb",
                "roslyn.apply-edits",
                WorkspaceRoot: root,
                Edits: edits),
            ct).ConfigureAwait(true);
        var editRes = resp.EditResult ?? new DevBoxRoslynEditResult(resp.Ok, [], [], string.Empty, resp.Error);
        if (editRes.Succeeded)
        {
            foreach (var modified in editRes.TouchedFiles)
            {
                await Publish(new DevBoxWorkspaceMutated(
                    Id.Key,
                    "roslyn-apply-edits",
                    modified,
                    worktreeId,
                    ExitCode: 0,
                    _clock.GetUtcNow())).ConfigureAwait(true);
            }
        }

        return editRes;
    }

    [ReadOnlyCall]
    public async Task<InoDartOutlineItem[]> DartOutline(
        string relativePath,
        string? worktreeId = null,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var text = await ReadFile(relativePath, worktreeId, ct).ConfigureAwait(true);
        var lines = text.Split('\n');
        var items = new List<InoDartOutlineItem>();

        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].TrimEnd('\r');
            var typeMatch = DartTypeRegex().Match(rawLine);
            if (typeMatch.Success)
            {
                items.Add(new InoDartOutlineItem(
                    typeMatch.Groups["kind"].Value,
                    typeMatch.Groups["name"].Value,
                    rawLine.Trim().TrimEnd('{').Trim(),
                    i + 1));
                continue;
            }

            var methodMatch = DartMethodRegex().Match(rawLine);
            if (methodMatch.Success)
            {
                var name = methodMatch.Groups["name"].Value;
                if (name is not ("if" or "for" or "while" or "switch" or "catch" or "return"))
                {
                    items.Add(new InoDartOutlineItem(
                        "method",
                        name,
                        rawLine.Trim().TrimEnd('{').Trim(),
                        i + 1));
                }
            }
        }

        return [.. items];
    }

    [ReadOnlyCall]
    public async Task<InoDartDiagnostic[]> DartAnalyze(
        string subDirectory = "ui",
        string? worktreeId = null,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var targetDir = string.IsNullOrWhiteSpace(subDirectory) || subDirectory == "."
            ? root
            : PathConfinement.ResolveUnder(root, NormalizeRelative(subDirectory), refuseLinks: true);

        if (!Directory.Exists(targetDir))
        {
            return [];
        }

        var dartExe = ExecutableLocator.Resolve("dart");
        var isBatchShim = dartExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
            || dartExe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        var cmdRes = await RunProcessWithTimeoutAsync(
            isBatchShim ? "cmd.exe" : dartExe,
            isBatchShim ? ["/c", dartExe, "analyze", "--format=machine"] : ["analyze", "--format=machine"],
            targetDir,
            timeoutSeconds: MaxGrainSubprocessSeconds,
            ct).ConfigureAwait(true);

        var combined = (cmdRes.Output + "\n" + cmdRes.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var diags = new List<InoDartDiagnostic>();
        foreach (var line in combined)
        {
            var parts = line.Split('|');
            if (parts.Length >= 8
                && int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ln)
                && int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var col))
            {
                var relFile = Path.IsPathRooted(parts[3]) ? Path.GetRelativePath(root, parts[3]).Replace('\\', '/') : parts[3].Replace('\\', '/');
                diags.Add(new InoDartDiagnostic(
                    Code: parts[2],
                    Severity: parts[0],
                    Message: string.Join("|", parts.Skip(7)),
                    RelativePath: relFile,
                    Line: ln,
                    Column: col));
            }
        }

        return [.. diags];
    }
}
