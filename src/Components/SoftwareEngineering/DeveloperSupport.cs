using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.SoftwareEngineering;

/// <summary>Per-lane runtime state tracked inside <see cref="DeveloperWorkbenchState"/>.</summary>
public sealed record DeveloperWorkerSlotState(
    string SlotId,
    string Label,
    string? IssueId = null,
    string? BranchName = null,
    string? MilestoneBranch = null,
    string DevBoxId = SweExperienceDefaults.DefaultDevBoxKey,
    string[]? OwnedPaths = null,
    int ReviewRound = 1,
    int MaxRounds = SweExperienceDefaults.MaxCodeReviewRounds,
    string Verdict = "Pending",
    string ConsoleLog = "Waiting for story dispatch...",
    DiffFileEntry[]? DiffFiles = null,
    string StatusLine = "Idle")
{
    public DeveloperWorkerSlotState() : this("dev-1", "Dev-1") { }

    public string[] EffectiveOwnedPaths => OwnedPaths ?? [];

    public DiffFileEntry[] EffectiveDiffFiles => DiffFiles ?? [];

    public bool Equals(DeveloperWorkerSlotState? other)
        => other is not null
            && SlotId == other.SlotId
            && Label == other.Label
            && IssueId == other.IssueId
            && BranchName == other.BranchName
            && MilestoneBranch == other.MilestoneBranch
            && DevBoxId == other.DevBoxId
            && ReviewRound == other.ReviewRound
            && MaxRounds == other.MaxRounds
            && Verdict == other.Verdict
            && ConsoleLog == other.ConsoleLog
            && StatusLine == other.StatusLine
            && EffectiveOwnedPaths.SequenceEqual(other.EffectiveOwnedPaths)
            && EffectiveDiffFiles.SequenceEqual(other.EffectiveDiffFiles);

    public override int GetHashCode()
        => HashCode.Combine(SlotId, IssueId, BranchName, ReviewRound, MaxRounds, Verdict, StatusLine);
}

/// <summary>Immutable aggregate state for <c>app.swe-dev</c> (<c>DeveloperWorkbenchScreen</c>).</summary>
public sealed record DeveloperWorkbenchState(
    string ActiveWorkerId,
    DeveloperWorkerSlotState[] Workers,
    string Status,
    bool ChatWorking = false,
    string? ActiveIssueId = null)
{
    public DeveloperWorkbenchState()
        : this(
            "dev-1",
            DeveloperSupport.CreateDefaultWorkers(),
            "SWE Developer Workbench ready · 3 parallel worker lanes idle.")
    { }

    [Invariant("ActiveWorkerId identifies a configured worker slot."), JsonIgnore]
    public bool ValidActiveWorker => Workers is { Length: > 0 }
        && Workers.Any(w => string.Equals(w.SlotId, ActiveWorkerId, StringComparison.Ordinal));

    [Invariant("Developer workbench maintains at least one worker lane."), JsonIgnore]
    public bool HasWorkers => Workers is { Length: > 0 };

    [JsonIgnore]
    public DeveloperWorkerSlotState ActiveWorker
        => Workers.FirstOrDefault(w => string.Equals(w.SlotId, ActiveWorkerId, StringComparison.Ordinal))
            ?? (Workers.Length > 0 ? Workers[0] : new DeveloperWorkerSlotState());

    public Decision<DeveloperWorkbenchState> SelectWorker(string? workerId)
    {
        var normalized = DeveloperSupport.NormalizeWorkerId(workerId);
        var rule = Decision.Rule(
            "unknown_worker_slot",
            normalized,
            id => Workers.All(w => !string.Equals(w.SlotId, id, StringComparison.Ordinal)),
            $"Worker slot '{workerId}' does not exist.");
        if (Decision.Check("select-worker", rule) is { } rejected)
        {
            return rejected;
        }

        var selected = Workers.First(w => string.Equals(w.SlotId, normalized, StringComparison.Ordinal));
        return Decision.Accept(this with
        {
            ActiveWorkerId = selected.SlotId,
            ActiveIssueId = selected.IssueId,
            Status = $"{selected.Label} · {selected.StatusLine}",
        });
    }

    public DeveloperWorkbenchState ApplyDispatched(IssueDispatchedToDev dispatched)
    {
        ArgumentNullException.ThrowIfNull(dispatched);
        var slotId = DeveloperSupport.ParseWorkerSlotId(dispatched.WorkerSlot);
        var branchName = $"feat/{DeveloperSupport.SanitizeSlug(dispatched.LinearIssueId)}";
        var owned = dispatched.OwnedPaths ?? [];
        var logEntry = string.Create(
            CultureInfo.InvariantCulture,
            $"[{slotId}] Dispatched {dispatched.LinearIssueId} on {branchName} (base: {dispatched.MilestoneBranch}, fence: {owned.Length} path(s))");

        var updated = Workers.Select(w =>
        {
            if (!string.Equals(w.SlotId, slotId, StringComparison.Ordinal))
            {
                return w;
            }

            return w with
            {
                IssueId = dispatched.LinearIssueId,
                BranchName = branchName,
                MilestoneBranch = dispatched.MilestoneBranch,
                DevBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(dispatched.DevBoxId),
                OwnedPaths = owned,
                ReviewRound = 1,
                MaxRounds = SweExperienceDefaults.MaxCodeReviewRounds,
                Verdict = "Pending",
                ConsoleLog = DeveloperSupport.AppendBoundedLog(w.ConsoleLog, logEntry),
                StatusLine = $"Working {dispatched.LinearIssueId} ({branchName})",
            };
        }).ToArray();

        return this with
        {
            ActiveWorkerId = slotId,
            ActiveIssueId = dispatched.LinearIssueId,
            Workers = updated,
            Status = $"Dispatched {dispatched.LinearIssueId} to {slotId}.",
        };
    }

    public DeveloperWorkbenchState ApplyPrOpened(StoryPrOpened opened)
    {
        ArgumentNullException.ThrowIfNull(opened);
        var target = Workers.FirstOrDefault(w => string.Equals(w.IssueId, opened.LinearIssueId, StringComparison.OrdinalIgnoreCase))
            ?? ActiveWorker;
        var logEntry = string.Create(
            CultureInfo.InvariantCulture,
            $"[{target.SlotId}] PR opened for {opened.LinearIssueId}: {opened.BranchName} @ {opened.HeadSha} (Review {opened.ReviewRound}/{SweExperienceDefaults.MaxCodeReviewRounds})");

        var updated = Workers.Select(w =>
        {
            if (!string.Equals(w.SlotId, target.SlotId, StringComparison.Ordinal))
            {
                return w;
            }

            return w with
            {
                IssueId = opened.LinearIssueId,
                BranchName = opened.BranchName,
                MilestoneBranch = opened.MilestoneBranch,
                DevBoxId = string.IsNullOrWhiteSpace(opened.DevBoxId) ? w.DevBoxId : opened.DevBoxId,
                ReviewRound = Math.Max(1, opened.ReviewRound),
                MaxRounds = SweExperienceDefaults.MaxCodeReviewRounds,
                Verdict = "Passed",
                ConsoleLog = DeveloperSupport.AppendBoundedLog(w.ConsoleLog, logEntry),
                StatusLine = $"Passed {opened.LinearIssueId} ({opened.HeadSha})",
            };
        }).ToArray();

        return this with
        {
            ActiveIssueId = opened.LinearIssueId,
            Workers = updated,
            Status = $"{opened.LinearIssueId} passed review ({opened.ReviewRound}/{SweExperienceDefaults.MaxCodeReviewRounds}).",
        };
    }

    public DeveloperWorkbenchState ApplyDiffUpdate(
        string? workerId,
        DiffFileEntry[] files,
        int reviewRound,
        int maxRounds,
        string verdict)
    {
        ArgumentNullException.ThrowIfNull(files);
        var targetId = string.IsNullOrWhiteSpace(workerId)
            ? ActiveWorkerId
            : DeveloperSupport.NormalizeWorkerId(workerId);

        var safeRound = Math.Max(1, reviewRound);
        var safeMax = Math.Max(1, maxRounds);
        var safeVerdict = Enum.TryParse<DiffVerdict>(verdict, ignoreCase: true, out var parsed)
            ? parsed.ToString()
            : nameof(DiffVerdict.Pending);

        var updated = Workers.Select(w =>
        {
            if (!string.Equals(w.SlotId, targetId, StringComparison.Ordinal))
            {
                return w;
            }

            return w with
            {
                DiffFiles = files,
                ReviewRound = safeRound,
                MaxRounds = safeMax,
                Verdict = safeVerdict,
                StatusLine = $"Review {safeRound}/{safeMax} · {safeVerdict} ({files.Length} file(s))",
            };
        }).ToArray();

        return this with
        {
            Workers = updated,
            Status = $"Diff updated for {targetId}: Review {safeRound}/{safeMax} · {safeVerdict}.",
        };
    }

    public DeveloperWorkbenchState AppendConsoleLog(string? workerId, string line)
    {
        var targetId = string.IsNullOrWhiteSpace(workerId)
            ? ActiveWorkerId
            : DeveloperSupport.NormalizeWorkerId(workerId);

        var updated = Workers.Select(w =>
            string.Equals(w.SlotId, targetId, StringComparison.Ordinal)
                ? w with { ConsoleLog = DeveloperSupport.AppendBoundedLog(w.ConsoleLog, line) }
                : w).ToArray();

        return this with { Workers = updated };
    }

    public bool Equals(DeveloperWorkbenchState? other)
        => other is not null
            && ActiveWorkerId == other.ActiveWorkerId
            && Status == other.Status
            && ChatWorking == other.ChatWorking
            && ActiveIssueId == other.ActiveIssueId
            && Workers.SequenceEqual(other.Workers);

    public override int GetHashCode()
        => HashCode.Combine(ActiveWorkerId, Status, ChatWorking, ActiveIssueId, Workers.Length);
}

/// <summary>
/// Cross-module twin helpers for <see cref="Screens.DeveloperWorkbenchScreen"/>, keeping
/// <c>IntoChat.OS.Modules.Linear</c>, <c>IntoChat.OS.Modules.AI</c>, and <c>DevBox</c>
/// namespaces outside <c>Screens/</c> per <c>ComponentFacts.ScreenMayUse</c>.
/// </summary>
public static class DeveloperSupport
{
    private const int MaxConsoleChars = 12_000;
    private static readonly ILogger Log = OsConsoleLog.For(typeof(DeveloperSupport));

    public static DeveloperWorkerSlotState[] CreateDefaultWorkers() =>
    [
        new("dev-1", "Dev-1"),
        new("dev-2", "Dev-2"),
        new("dev-3", "Dev-3"),
    ];

    public static string ParseWorkerSlotId(int workerSlot)
    {
        var clamped = Math.Clamp(workerSlot, 1, SweExperienceDefaults.DefaultMaxParallelWorkers);
        return string.Create(CultureInfo.InvariantCulture, $"dev-{clamped}");
    }

    public static string NormalizeWorkerId(string? workerId)
    {
        if (string.IsNullOrWhiteSpace(workerId))
        {
            return "dev-1";
        }

        var trimmed = workerId.Trim().ToLowerInvariant();
        return trimmed switch
        {
            "1" or "dev1" or "dev-1" => "dev-1",
            "2" or "dev2" or "dev-2" => "dev-2",
            "3" or "dev3" or "dev-3" => "dev-3",
            _ => trimmed,
        };
    }

    public static string SanitizeSlug(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "story";
        }

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                sb.Append('-');
            }
        }

        var cleaned = sb.ToString().Trim('-');
        return cleaned.Length == 0 ? "story" : cleaned;
    }

    public static string FormatOwnedPathsBadge(string[] ownedPaths)
    {
        ArgumentNullException.ThrowIfNull(ownedPaths);
        return ownedPaths.Length switch
        {
            0 => "Fence: Unscoped",
            1 => $"Fence: {ownedPaths[0]}",
            _ => string.Create(CultureInfo.InvariantCulture, $"Fence: {ownedPaths.Length} paths"),
        };
    }

    public static SetDiff BuildSetDiff(DeveloperWorkerSlotState worker)
    {
        ArgumentNullException.ThrowIfNull(worker);
        return new SetDiff(
            worker.EffectiveDiffFiles,
            ReviewRound: Math.Max(1, worker.ReviewRound),
            MaxRounds: Math.Max(1, worker.MaxRounds),
            Verdict: worker.Verdict);
    }

    public static string AppendBoundedLog(string existing, string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return existing;
        }

        var clean = line.TrimEnd();
        var combined = string.IsNullOrWhiteSpace(existing) || existing == "Waiting for story dispatch..."
            ? clean
            : $"{existing}\n{clean}";

        return combined.Length <= MaxConsoleChars
            ? combined
            : combined[^MaxConsoleChars..];
    }

    public static async Task<string> AskDeveloperAsync(
        IBrain brain,
        INeuronContext context,
        DeveloperWorkbenchState state,
        string prompt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(state);

        var trimmedPrompt = string.IsNullOrWhiteSpace(prompt)
            ? "Summarize the active worker lane status."
            : prompt.Trim();
        var worker = state.ActiveWorker;

        var issueDetail = await TryReadIssueSummaryAsync(brain, context, worker.IssueId, ct).ConfigureAwait(false);
        var devBoxDetail = await TryReadDevBoxSummaryAsync(brain, context, worker.DevBoxId, ct).ConfigureAwait(false);

        if (OptionalNeuron<ILLM>(brain, context, ILLM.DefaultKey) is { } llm)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Worker Lane: {worker.Label} ({worker.SlotId})");
                sb.AppendLine($"Issue: {worker.IssueId ?? "none"}");
                sb.AppendLine($"Branch: {worker.BranchName ?? "unassigned"} (base: {worker.MilestoneBranch ?? "main"})");
                sb.AppendLine($"Review: {worker.ReviewRound}/{worker.MaxRounds} · Verdict: {worker.Verdict}");
                sb.AppendLine($"OwnedPaths: {(worker.EffectiveOwnedPaths.Length == 0 ? "none" : string.Join(", ", worker.EffectiveOwnedPaths))}");
                if (!string.IsNullOrWhiteSpace(issueDetail))
                {
                    sb.AppendLine($"Issue Detail: {issueDetail}");
                }

                if (!string.IsNullOrWhiteSpace(devBoxDetail))
                {
                    sb.AppendLine($"DevBox: {devBoxDetail}");
                }

                sb.AppendLine($"User Question: {trimmedPrompt}");

                var answer = await llm.Ask(
                    sb.ToString(),
                    "You are @developer on the IntoChat SWE Developer Workbench. Answer concisely with exact branch, fence, Roslyn, and test details.",
                    cancellationToken: ct).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(answer))
                {
                    return answer.Trim();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
            {
                Log.LogSwallowed(ex, "ILLM query failed in DeveloperSupport; returning deterministic workbench summary.");
            }
        }

        return BuildFallbackReply(worker, trimmedPrompt, issueDetail, devBoxDetail);
    }

    private static string BuildFallbackReply(
        DeveloperWorkerSlotState worker,
        string prompt,
        string? issueDetail,
        string? devBoxDetail)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"**{worker.Label}** (`{worker.SlotId}`) · Review `{worker.ReviewRound}/{worker.MaxRounds}` · **{worker.Verdict}**");
        if (!string.IsNullOrWhiteSpace(worker.IssueId))
        {
            sb.Append(CultureInfo.InvariantCulture, $" · Issue `{worker.IssueId}`");
        }

        if (!string.IsNullOrWhiteSpace(worker.BranchName))
        {
            sb.Append(CultureInfo.InvariantCulture, $" on `{worker.BranchName}`");
        }

        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Fence: {FormatOwnedPathsBadge(worker.EffectiveOwnedPaths)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Diff files: {worker.EffectiveDiffFiles.Length}");
        if (!string.IsNullOrWhiteSpace(issueDetail))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Linear: {issueDetail}");
        }

        if (!string.IsNullOrWhiteSpace(devBoxDetail))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- DevBox: {devBoxDetail}");
        }

        sb.Append(CultureInfo.InvariantCulture, $"- Prompt noted: \"{prompt}\"");
        return sb.ToString();
    }

    private static async Task<string?> TryReadIssueSummaryAsync(
        IBrain brain,
        INeuronContext context,
        string? issueId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(issueId)
            || OptionalNeuron<ILinearIssue>(brain, context, issueId) is not { } issue)
        {
            return null;
        }

        try
        {
            var state = await issue.State(ct).ConfigureAwait(false);
            return $"{state.Identifier} [{state.Status}] {state.Title}".Trim();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Log.LogSwallowed(ex, "Failed reading Linear issue summary for developer workbench.");
            return null;
        }
    }

    private static async Task<string?> TryReadDevBoxSummaryAsync(
        IBrain brain,
        INeuronContext context,
        string devBoxId,
        CancellationToken ct)
    {
        if (OptionalNeuron<IDevBox>(brain, context, DevBoxKeyCodec.NormalizeDevBoxKey(devBoxId)) is not { } devBox)
        {
            return null;
        }

        try
        {
            var info = await devBox.Status(ct).ConfigureAwait(false);
            return $"{info.Key} ({info.Lifecycle}, branch {info.ActiveBranch ?? "main"})";
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Log.LogSwallowed(ex, "Failed reading DevBox status for developer workbench.");
            return null;
        }
    }

    private static T? OptionalNeuron<T>(IBrain brain, INeuronContext context, string key) where T : class
    {
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(T));
            return type is not null && context.ClassOf(type) is not null ? brain.Get<T>(key) : null;
        }
        catch (InvalidOperationException ex)
        {
            Log.LogSwallowed(ex, "Optional neuron lookup unavailable in detached screen context.");
            return null;
        }
    }
}
