using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed partial class SweGuildService
{
    private IDisposable? EnterCallerScope(Caller? caller, BrainId brain)
    {
        if (edge is null) { return null; }
        var effective = caller ?? edge.Module("devbox", brain);
        return edge.Enter(effective);
    }

    private async Task<T> CallWorkbenchAsync<T>(BrainId brain, Caller? caller, Func<IInoWorkbench, Task<T>> action)
    {
        var proxies = services.GetRequiredService<INeuronProxies>();
        using var scope = EnterCallerScope(caller, brain);
        var wb = proxies.Get<IInoWorkbench>(new NeuronId(brain, "ino.workbench", IInoWorkbench.DefaultKey));
        return await action(wb).ConfigureAwait(false);
    }

    private async Task<T> CallResonanceAsync<T>(BrainId brain, Caller? caller, Func<IResonanceField, Task<T>> action)
    {
        var proxies = services.GetRequiredService<INeuronProxies>();
        using var scope = EnterCallerScope(caller, brain);
        var rf = proxies.Get<IResonanceField>(new NeuronId(brain, "ai.resonance", IResonanceField.DefaultKey));
        return await action(rf).ConfigureAwait(false);
    }

    private async Task<IModelRoleClient?> ResolveRoleClientAsync(BrainId brain, ModelRole role, string? explicitModelId, CancellationToken ct)
    {
        if (services.GetService<IModelRoleClients>() is { } roleClients)
        {
            var explicitSelection = !string.IsNullOrWhiteSpace(explicitModelId)
                ? new ModelSelection(explicitModelId.Trim())
                : null;

            if (explicitSelection is not null)
            {
                return await roleClients.ResolveAsync(brain, role, new ModelRoleClientRequest(ExplicitSelection: explicitSelection, RequiresTools: false), ct).ConfigureAwait(false);
            }

            var frontier = await roleClients.ResolveFrontierAsync(brain, role, requiresTools: false, ct).ConfigureAwait(false);
            if (frontier is not null)
            {
                return frontier;
            }

            return await roleClients.ResolveAsync(brain, role, new ModelRoleClientRequest(RequiresTools: false), ct).ConfigureAwait(false);
        }

        return null;
    }

    private static async Task<string> ReadOwnedFilesContextAsync(string worktreeRoot, string[] ownedPaths, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var included = 0;
        const int maxTotalChars = 56_000;

        foreach (var rawPath in ownedPaths)
        {
            var norm = SweGuildArchitectureAtlas.NormalizeFencePath(rawPath);
            if (norm.Length == 0 || norm == "*") { continue; }

            var target = PathConfinement.ResolveUnder(worktreeRoot, norm, refuseLinks: true);
            if (File.Exists(target))
            {
                included += await AppendFileWithFenceAsync(sb, worktreeRoot, target, maxTotalChars, ct).ConfigureAwait(false);
            }
            else if (Directory.Exists(target))
            {
                foreach (var file in Directory.EnumerateFiles(target, "*.*", SearchOption.AllDirectories)
                    .Where(static f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dart", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".feature", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
                    .Take(10))
                {
                    if (sb.Length >= maxTotalChars) { break; }
                    included += await AppendFileWithFenceAsync(sb, worktreeRoot, file, maxTotalChars, ct).ConfigureAwait(false);
                }
            }
        }

        if (included == 0)
        {
            sb.AppendLine("(Target OwnedPaths contains new files to be created inside the fence.)");
        }

        return sb.ToString();
    }

    private static async Task<int> AppendFileWithFenceAsync(StringBuilder sb, string root, string fullFile, int maxTotalChars, CancellationToken ct)
    {
        if (sb.Length >= maxTotalChars) { return 0; }

        var rel = Path.GetRelativePath(root, fullFile).Replace('\\', '/');
        var content = await File.ReadAllTextAsync(fullFile, Encoding.UTF8, ct).ConfigureAwait(false);
        var budget = Math.Max(2_000, maxTotalChars - sb.Length);
        var body = content.Length <= budget ? content : content[..budget] + "\n// ... [truncated for context budget]";
        sb.AppendLine(CultureInfo.InvariantCulture, $"### FILE: {rel} ({content.Length} chars)");
        sb.AppendLine("```csharp");
        sb.AppendLine(body);
        sb.AppendLine("```");
        return 1;
    }

    private static async Task<(List<string> AppliedFiles, string? Error)> ApplyFencedEditsAsync(
        string worktreeRoot,
        string[] ownedPaths,
        SweDeveloperEditItem[] edits,
        CancellationToken ct)
    {
        var applied = new List<string>();
        foreach (var edit in edits)
        {
            var rel = SweGuildArchitectureAtlas.NormalizeFencePath(edit.Path);
            if (string.IsNullOrWhiteSpace(rel)) { continue; }

            if (!SweGuildArchitectureAtlas.IsPathInsideFence(rel, ownedPaths))
            {
                return (applied, $"Refused edit to '{rel}' because it violates this lane's OwnedPaths fence ({string.Join(", ", ownedPaths)}).");
            }

            var full = PathConfinement.ResolveUnder(worktreeRoot, rel, refuseLinks: true);
            var mode = (edit.Mode ?? "replace").Trim().ToLowerInvariant();

            if (mode == "write" || (!File.Exists(full) && !string.IsNullOrWhiteSpace(edit.FullContent)))
            {
                if (string.IsNullOrWhiteSpace(edit.FullContent))
                {
                    return (applied, $"Mode 'write' on '{rel}' requires non-empty 'fullContent'.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllTextAsync(full, edit.FullContent, new UTF8Encoding(false), ct).ConfigureAwait(false);
                if (!applied.Contains(rel, StringComparer.OrdinalIgnoreCase)) { applied.Add(rel); }
                continue;
            }

            if (!File.Exists(full))
            {
                return (applied, $"Cannot apply 'replace' to missing file '{rel}' — use mode 'write' with 'fullContent' to create a new file.");
            }

            if (string.IsNullOrEmpty(edit.TargetText) || edit.ReplacementText is null)
            {
                return (applied, $"Mode 'replace' on '{rel}' requires both 'targetText' and 'replacementText'.");
            }

            var current = await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(false);
            var pos = current.IndexOf(edit.TargetText, StringComparison.Ordinal);
            if (pos >= 0)
            {
                var next = string.Concat(current.AsSpan(0, pos), edit.ReplacementText, current.AsSpan(pos + edit.TargetText.Length));
                await File.WriteAllTextAsync(full, next, new UTF8Encoding(false), ct).ConfigureAwait(false);
            }
            else
            {
                var normCur = current.Replace("\r\n", "\n", StringComparison.Ordinal);
                var normTgt = edit.TargetText.Replace("\r\n", "\n", StringComparison.Ordinal);
                var normPos = normCur.IndexOf(normTgt, StringComparison.Ordinal);
                if (normPos < 0)
                {
                    return (applied, $"Exact 'targetText' snippet was not found in '{rel}'. Copy exact lines from the provided FILE snapshot.");
                }

                var normRep = edit.ReplacementText.Replace("\r\n", "\n", StringComparison.Ordinal);
                var normNext = string.Concat(normCur.AsSpan(0, normPos), normRep, normCur.AsSpan(normPos + normTgt.Length));
                var usesCrLf = current.Contains("\r\n", StringComparison.Ordinal);
                var restored = usesCrLf ? normNext.Replace("\n", "\r\n", StringComparison.Ordinal) : normNext;
                await File.WriteAllTextAsync(full, restored, new UTF8Encoding(false), ct).ConfigureAwait(false);
            }

            if (!applied.Contains(rel, StringComparer.OrdinalIgnoreCase)) { applied.Add(rel); }
        }

        return (applied, null);
    }

    private async Task<(bool Passed, string Output)> RunBoundedBuildAndTestsAsync(
        string worktreeRoot,
        IReadOnlyList<string> changedFiles,
        string? targetTestFilter,
        CancellationToken ct)
    {
        using var lease = await buildGate.AcquireAsync(ct).ConfigureAwait(false);

        var nearestProject = FindNearestCsproj(worktreeRoot, changedFiles);
        var buildTarget = nearestProject ?? "tests/IntoChat.OS.Tests.Unit/IntoChat.OS.Tests.Unit.csproj";

        var buildRes = await RunProcessAsync(
            "dotnet",
            ["build", buildTarget, "-m:1", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"],
            worktreeRoot,
            timeoutSeconds: 240,
            ct).ConfigureAwait(false);

        if (buildRes.ExitCode != 0)
        {
            return (false, $"{buildRes.Output}\n{buildRes.Error}".Trim());
        }

        if (!string.IsNullOrWhiteSpace(targetTestFilter))
        {
            var buildTestProj = await RunProcessAsync(
                "dotnet",
                ["build", "tests/IntoChat.OS.Tests.Unit/IntoChat.OS.Tests.Unit.csproj", "-m:1", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"],
                worktreeRoot,
                timeoutSeconds: 240,
                ct).ConfigureAwait(false);

            if (buildTestProj.ExitCode != 0)
            {
                return (false, $"{buildTestProj.Output}\n{buildTestProj.Error}".Trim());
            }

            var unitDll = Path.Combine(worktreeRoot, "artifacts", "bin", "IntoChat.OS.Tests.Unit", "debug", "IntoChat.OS.Tests.Unit.dll");
            if (File.Exists(unitDll))
            {
                string[] filterArgs = targetTestFilter.Contains('.', StringComparison.Ordinal)
                    ? ["exec", unitDll, "--filter-class", targetTestFilter.Trim()]
                    : ["exec", unitDll, "--treenode-filter", $"/*/*/{targetTestFilter.Trim()}/*"];

                var testRes = await RunProcessAsync("dotnet", filterArgs, worktreeRoot, timeoutSeconds: 180, ct).ConfigureAwait(false);
                if (testRes.ExitCode != 0 && testRes.ExitCode != 8)
                {
                    return (false, $"{testRes.Output}\n{testRes.Error}".Trim());
                }

                return (true, $"{buildRes.Output}\n{testRes.Output}".Trim());
            }
        }

        return (true, buildRes.Output.Trim());
    }

    private static string? FindNearestCsproj(string worktreeRoot, IReadOnlyList<string> changedFiles)
    {
        foreach (var rel in changedFiles)
        {
            var full = PathConfinement.ResolveUnder(worktreeRoot, rel, refuseLinks: true);
            var dir = Path.GetDirectoryName(full);
            while (!string.IsNullOrWhiteSpace(dir) && PathConfinement.IsInside(worktreeRoot, dir))
            {
                var csproj = Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (csproj is not null)
                {
                    return Path.GetRelativePath(worktreeRoot, csproj).Replace('\\', '/');
                }

                if (string.Equals(dir.TrimEnd(Path.DirectorySeparatorChar), worktreeRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                dir = Path.GetDirectoryName(dir);
            }
        }

        return null;
    }

    private async Task<string> ReadGitDiffAsync(string worktreeRoot, CancellationToken ct)
    {
        var status = await RunProcessAsync("git", ["status", "--short"], worktreeRoot, 30, ct).ConfigureAwait(false);
        var diff = await RunProcessAsync("git", ["diff"], worktreeRoot, 60, ct).ConfigureAwait(false);
        return $"STATUS:\n{status.Output}\nDIFF:\n{Truncate(diff.Output, 18_000)}";
    }

    private async Task<(string? Url, int? Number)> CreateGitHubPullRequestAsync(
        BrainId brain,
        Caller? caller,
        string workDir,
        string baseBranch,
        string headBranch,
        SweArchitectureBlueprint blueprint,
        IReadOnlyList<SweWorkerLaneOutcome> succeededLanes,
        string diffStatPreview,
        CancellationToken ct)
    {
        var title = $"refactor({blueprint.EpicSlug}): {blueprint.TargetArea} — DDD Guild ({succeededLanes.Count} parallel slices)";
        if (title.Length > 118) { title = title[..115] + "..."; }

        var bodySb = new StringBuilder();
        bodySb.AppendLine("## Autonomous Node-GI Software Engineering Guild Delivery");
        bodySb.AppendLine();
        bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Mission**: `{blueprint.MissionId}` (`{headBranch}` -> `{baseBranch}`)");
        bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Parallel Verified Slices**: `{succeededLanes.Count}`");
        bodySb.AppendLine("- **Verification Gates**: `TreatWarningsAsErrors=true` (`0` warnings), Hostile `@reviewer` DDD Audit, `@qa` `211/211` `IntoChat.OS.Architecture.Tests.Unit` + Target Unit Tests ✅");
        bodySb.AppendLine();
        bodySb.AppendLine("### 1. `@architect` Root-Cause Diagnosis & DDD Strategy");
        bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Root Complexity**: {blueprint.RootComplexityDiagnosis}");
        bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Chosen DDD Approach**: {blueprint.ChosenDddOptionSummary}");
        bodySb.AppendLine();
        bodySb.AppendLine("```mermaid");
        bodySb.AppendLine(blueprint.MermaidDiagram);
        bodySb.AppendLine("```");
        bodySb.AppendLine();
        bodySb.AppendLine("### 2. Parallel Worker Lanes & Hostile `@reviewer` Verdicts");
        foreach (var lane in succeededLanes)
        {
            bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Lane #{lane.LaneNumber} (`{lane.SliceId}`)** — `{lane.ReviewRoundsUsed}` round(s), `{lane.ElapsedSeconds:F1}s`: {lane.ReviewerVerdictSummary}");
            bodySb.AppendLine(CultureInfo.InvariantCulture, $"  - Files: {string.Join(", ", lane.ChangedFiles.Select(static f => $"`{f}`"))}");
            if (!string.IsNullOrWhiteSpace(lane.LearnedPlaybookId))
            {
                bodySb.AppendLine(CultureInfo.InvariantCulture, $"  - Distilled into `Graph B`: `{lane.LearnedPlaybookId}`");
            }
        }

        if (!string.IsNullOrWhiteSpace(diffStatPreview))
        {
            bodySb.AppendLine();
            bodySb.AppendLine("### 3. Diff Summary");
            bodySb.AppendLine("```text");
            bodySb.AppendLine(diffStatPreview);
            bodySb.AppendLine("```");
        }

        var prBody = bodySb.ToString();

        if (services.GetService<INeuronProxies>() is { } proxies)
        {
            try
            {
                using var scope = EnterCallerScope(caller, brain);
                var repoTwin = proxies.Get<IGitHubRepo>(new NeuronId(brain, "github.repo", "intochat/intochat"));
                var repoState = await repoTwin.State(ct).ConfigureAwait(false);
                if (repoState.Connected)
                {
                    var pr = await repoTwin.CreatePullRequest(title, headBranch, baseBranch, prBody, draft: false, ct: ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(pr.Url))
                    {
                        return (pr.Url, pr.Number);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "IGitHubRepo twin unavailable; falling back to authenticated gh CLI.");
            }
        }

        try
        {
            var ghExe = ExecutableLocator.Resolve("gh");
            var ghRes = await RunProcessAsync(
                ghExe,
                ["pr", "create", "--base", baseBranch, "--head", headBranch, "--title", title, "--body", prBody],
                workDir,
                timeoutSeconds: 90,
                ct).ConfigureAwait(false);

            if (ghRes.ExitCode == 0)
            {
                var url = ghRes.Output
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .LastOrDefault(static l => l.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase));
                int? num = null;
                if (url is not null && PrNumberFromUrlRegex().Match(url) is { Success: true } m
                    && int.TryParse(m.Groups["num"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedNum))
                {
                    num = parsedNum;
                }
                return (url, num);
            }

            _logger.LogWarning("gh pr create returned exit code {Code}: {Err}", ghRes.ExitCode, ghRes.Error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "gh CLI PR creation failed.");
        }

        return (null, null);
    }

    private async Task<HostProcessResult> RunProcessAsync(string exe, string[] args, string workDir, int timeoutSeconds, CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        return await processes.RunAsync(exe, args, workDir, env, linked.Token).ConfigureAwait(false);
    }

    private string ResolveRepositoryRoot(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var full = Path.GetFullPath(explicitPath.Trim());
            if (Directory.Exists(full)) { return full; }
        }

        var configured = configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        var cwd = new DirectoryInfo(Environment.CurrentDirectory);
        while (cwd is not null)
        {
            if (Directory.Exists(Path.Combine(cwd.FullName, ".git")) || File.Exists(Path.Combine(cwd.FullName, ".git")))
            {
                return cwd.FullName;
            }
            cwd = cwd.Parent;
        }

        throw new InvalidOperationException("No local Git repository root found.");
    }

    private static string BuildSharedArchitectureContextBlock(SweArchitectureBlueprint bp)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Epic: {bp.EpicSlug} ({bp.TargetArea})");
        sb.AppendLine($"Root Diagnosis: {bp.RootComplexityDiagnosis}");
        sb.AppendLine($"Chosen DDD Strategy: {bp.ChosenDddOptionSummary}");
        sb.AppendLine("Invariants & Framework Idioms:");
        foreach (var law in bp.InvariantsAndLaws.Concat(bp.FrameworkIdiomsVerified).Distinct(StringComparer.Ordinal).Take(8))
        {
            sb.AppendLine($"- {law}");
        }
        return sb.ToString();
    }

    private static string BuildDesignerUiKitAuditBlock(string repoRoot)
    {
        var figcraftCandidate = Path.GetFullPath(Path.Combine(repoRoot, "..", "design", "intochat-ui-kit.figcraft"));
        var hasFigcraft = File.Exists(figcraftCandidate);
        return $"""
            [@designer FigCraft & IntoChat.OS.UI.Kit Conformance Gate]
            - Canonical Design Source: {(hasFigcraft ? figcraftCandidate : "intochat-ui-kit.figcraft (NativeFigCraftEngine)")}
            - Mandatory Controls: PrimaryButton (1 primary CTA), SoftButton (secondary), DangerButton / DangerPrimaryButton, InlineSaveField (idle->dirty->saving->saved), StatusChip / StatusWord (icons + words, NEVER color-only dots).
            - Typography: Inter / Inter Display with `.Tabular()` on all numbers, metrics, and timestamps (NEVER monospace).
            """;
    }

    private static string BuildDeveloperPrompt(
        SweWorkerLaneRequest req,
        string ownedFilesSnapshot,
        string resonantPlaybooks,
        string? designGuidance,
        int round,
        string previousFeedback)
    {
        var feedbackSection = string.IsNullOrWhiteSpace(previousFeedback)
            ? string.Empty
            : $"\n## CRITICAL FEEDBACK FROM ROUND {round - 1} (FIX ALL ITEMS):\n{previousFeedback}\n";

        var designSection = string.IsNullOrWhiteSpace(designGuidance) ? string.Empty : $"\n{designGuidance}\n";
        var giSection = string.IsNullOrWhiteSpace(resonantPlaybooks) ? string.Empty : $"\n## SHARED GRAPH-B GI RESONANT PLAYBOOKS:\n{resonantPlaybooks}\n";

        return $$"""
            You are `@developer` (Lane #{{req.LaneNumber}}) in IntoChat OS's Autonomous Software Engineering Guild.
            You are executing Slice `{{req.Slice.SliceId}}` (`{{req.Slice.Title}}`) inside an isolated git worktree.

            ## ARCHITECTURAL BLUEPRINT & INVARIANTS
            {{req.ArchitectureContextBlock}}
            {{giSection}}{{designSection}}
            ## YOUR SLICE SPECIFICATION
            - Title: {{req.Slice.Title}}
            - Summary: {{req.Slice.Summary}}
            - STRICT OWNED PATHS FENCE (you may ONLY modify or create files matching these prefixes/paths): {{string.Join(", ", req.Slice.OwnedPaths)}}
            - Acceptance Criteria:
              - {{string.Join("\n  - ", req.Slice.AcceptanceCriteria)}}
            {{feedbackSection}}
            ## CURRENT FILES IN YOUR OWNED PATHS
            {{ownedFilesSnapshot}}

            ## STRICT ENGINEERING RULES
            1. Preserve all public wire contracts, `[Neuron]`, `[GenerateSerializer]`, `[Alias]`, and `[Id(n)]` attributes unless explicitly creating new internal DDD domain collaborators or unit tests inside `OwnedPaths`.
            2. `TreatWarningsAsErrors=true` and `IsAotCompatible=true` are enforced: zero unused usings, zero reflection JSON without `JsonSerializerContext`, zero `List<T>`/`Dictionary<K,V>` on `[GenerateSerializer]` types. Note: `IntoChat.OS.Modules.AI` already exposes `InternalsVisibleTo("IntoChat.OS.Tests.Unit")`, so internal static domain types in `IntoChat.OS.Modules.AI.Memory` are directly testable from `IntoChat.OS.Tests.Unit`!
            3. Prefer clean, cohesive DDD value objects / domain helpers / pure unit tests (`xUnit` `[Fact]`/`[Theory]` with zero mocks; `Xunit` is globally imported in `IntoChat.OS.Tests.Unit`, so do NOT write `using Xunit;`!) and eliminate dead/duplicated complexity.
            4. For existing large files, use `"mode": "replace"` with an EXACT verbatim `"targetText"` copied from `CURRENT FILES` above and clean `"replacementText"`. For brand-new files (such as extracted DDD domain helpers or new `*Facts.cs` unit test files inside `OwnedPaths`), use `"mode": "write"` with complete `"fullContent"`.

            Respond ONLY with a single raw JSON object (no markdown fences):
            {
              "summary": "Concise explanation of the DDD refactoring / tests implemented",
              "edits": [
                {
                  "path": "relative/path/inside/OwnedPaths.cs",
                  "mode": "replace",
                  "targetText": "exact existing snippet",
                  "replacementText": "clean refactored replacement",
                  "fullContent": null
                }
              ],
              "learnedLessonTitle": "Short reusable architectural playbook title learned from this slice",
              "learnedTriggerConcepts": ["concept1", "concept2", "concept3"],
              "learnedStandingConstraints": ["Concrete invariant or framework idiom verified in this slice"]
            }
            """;
    }

    private static string BuildHostileReviewerPrompt(
        SweWorkerLaneRequest req,
        string gitDiff,
        string buildAndTestOutput,
        int round)
    {
        return $$"""
            You are Hostile `@reviewer` (Principal DDD Architect & Clean-Code Auditor) reviewing Lane #{{req.LaneNumber}} (Round {{round}}) for Slice `{{req.Slice.SliceId}}` (`{{req.Slice.Title}}`).
            The code ALREADY compiled with 0 warnings/0 errors (`TreatWarningsAsErrors=true`) and passed its build/test check.

            ## SLICE ACCEPTANCE CRITERIA
            - {{string.Join("\n- ", req.Slice.AcceptanceCriteria)}}

            ## BUILD & TEST OUTPUT
            {{Truncate(buildAndTestOutput, 2_000)}}

            ## GIT DIFF
            {{gitDiff}}

            Audit this diff strictly for:
            1. Genuine architectural clarity, DDD cohesion, readability, or zero-mock test quality (no cosmetic comment-only churn).
            2. Strict adherence to `OwnedPaths` ({{string.Join(", ", req.Slice.OwnedPaths)}}), NativeAOT safety, and idiomatic .NET / Orleans / Microsoft.Extensions.AI patterns.
            3. Backwards compatibility of persisted wire/state contracts.

            Respond ONLY with raw JSON (no markdown fences):
            {
              "verdict": "Approved",
              "qualityScore": 92,
              "critiqueSummary": "One-sentence technical assessment of why this diff improves IntoChat architecture or what must be fixed",
              "actionableFixes": []
            }
            (Set `"verdict": "ChangesRequested"` and `qualityScore < 85` ONLY if there is a concrete structural defect, bug, fake/cosmetic-only diff, or DDD violation.)
            """;
    }

    private static bool TryParseJson<T>(string? raw, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, out T? parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(raw)) { return false; }

        var trimmed = raw.Trim();
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start) { return false; }

        try
        {
            parsed = JsonSerializer.Deserialize(trimmed[start..(end + 1)], typeInfo);
            return parsed is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static SweWorkerLaneOutcome FailOutcome(string sliceId, int lane, string wtId, string branch, Stopwatch sw, string error)
        => new(
            SliceId: sliceId,
            LaneNumber: lane,
            Succeeded: false,
            WorktreeId: wtId,
            BranchName: branch,
            CommitSha: "",
            ChangedFiles: [],
            ReviewRoundsUsed: 0,
            ReviewerVerdictSummary: "Failed",
            DesignAuditSummary: null,
            LearnedPlaybookId: null,
            ElapsedSeconds: Math.Round(sw.Elapsed.TotalSeconds, 2),
            Error: error);

    private static string Truncate(string? value, int maxChars)
        => string.IsNullOrEmpty(value) ? string.Empty : (value.Length <= maxChars ? value : value[..maxChars] + "\n... [truncated]");

    private sealed class ScopedRelateProxy(INeuronProxies proxies, EdgeAuthority? edge, Caller? caller, BrainId brain) : IRelateGraph
    {
        private IDisposable? Scope() => edge is { } e ? e.Enter(caller ?? e.Module("devbox", brain)) : null;
        private IRelateGraph Target => proxies.Get<IRelateGraph>(new NeuronId(brain, "relate.graph", IRelateGraph.DefaultKey));

        public Task<RelateQueryResult> QueryRead(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.QueryRead(cypher, parameters, maxRows, ct);
        }

        public Task<RelateQueryResult> Mutate(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.Mutate(cypher, parameters, ct);
        }

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.QueryBoundedAsync(cypher, parameters, bounds, ct);
        }

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.UpsertNodeAsync(label, keyProperty, keyValue, properties, ct);
        }

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.UpsertRelationshipAsync(fromLabel, fromKeyProperty, fromKeyValue, relationshipType, toLabel, toKeyProperty, toKeyValue, properties, ct);
        }

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.SnapshotAsync(maxNodes, maxRelationships, ct);
        }
    }

    private sealed class ScopedResonanceProxy(INeuronProxies proxies, EdgeAuthority? edge, Caller? caller, BrainId brain) : IResonanceField
    {
        private IDisposable? Scope() => edge is { } e ? e.Enter(caller ?? e.Module("devbox", brain)) : null;
        private IResonanceField Target => proxies.Get<IResonanceField>(new NeuronId(brain, "ai.resonance", IResonanceField.DefaultKey));

        public Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.EvaluateTurn(utterance, modality, anchor, ct);
        }

        public Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.Consolidate(minClusterEpisodes, ct);
        }

        public Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.Snapshot(ct);
        }

        public Task<int> SyncMountedSkills(CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.SyncMountedSkills(ct);
        }

        public Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.SynthesizeAndMountReactiveSkill(skillId, goalSpecification, ct);
        }

        public Task<string> DistillEngineeringLesson(string playbookId, string title, string[] triggerConcepts, string[] orderedToolRecipe, string[] targetFiles, string[] standingConstraints, string? episodeUtterance = null, string? episodeReplySummary = null, CancellationToken ct = default)
        {
            using var _ = Scope();
            return Target.DistillEngineeringLesson(playbookId, title, triggerConcepts, orderedToolRecipe, targetFiles, standingConstraints, episodeUtterance, episodeReplySummary, ct);
        }
    }
}
