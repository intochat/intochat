using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Confirmation;
using IntoChat.OS.Modules.Apps.Session;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

internal sealed class CodebaseTrashCoordinator(
    ILogger? logger,
    Func<CodebaseSessionInfo> readState,
    Func<CodebaseSessionPorts> getPorts,
    Func<string> getCallerName,
    Func<CodebaseSessionInfo, Task> storeState,
    Func<CodebaseSessionInfo, CodebaseSelectionChanged, Task> saveWithSelectionChanged)
{
    public async Task<CodebaseTrashResult> RequestTrashAsync(string? path, CancellationToken ct)
    {
        var state = readState();
        var raw = string.IsNullOrWhiteSpace(path) ? state.Selection?.Path : path;
        var clean = CodebaseSessionProjection.ValidateRelativePath(raw);
        if (clean is null || state.Repository is null)
        {
            return new CodebaseTrashResult(raw, null, false, false, "invalid", "A repository and a relative path are required to trash a file.");
        }
        if (!TryResolveConfined(state.Repository, clean, out var full, out var pathError))
        {
            return new CodebaseTrashResult(clean, null, false, false, "invalid", pathError);
        }
        if (!File.Exists(full)) { return new CodebaseTrashResult(clean, null, false, false, "missing", $"'{clean}' does not exist in {state.Repository}."); }
        if (state.PendingTrash.FirstOrDefault(p => string.Equals(p.Path, clean, StringComparison.Ordinal)) is { } waiting)
        {
            return new CodebaseTrashResult(clean, waiting.PlanId, false, false, "pending", $"Awaiting the person's confirmation to trash '{clean}'.");
        }
        return await ExecuteConfirmFlowAsync(state, clean, full, ct).ConfigureAwait(false);
    }

    private async Task<CodebaseTrashResult> ExecuteConfirmFlowAsync(CodebaseSessionInfo state, string clean, string full, CancellationToken ct)
    {
        var plan = new ConfirmationPlan(
            "trash-" + Guid.NewGuid().ToString("N"), ConfirmationAction.Delete, Destructive: true,
            "Trash file?", $"Remove '{clean}' from the working tree. This cannot be undone from the codebase session.",
            "Trash", "Keep", clean)
        { RequiresPerson = true, Kind = "codebase.trash", Subject = clean };

        var (approved, pending) = await getPorts().ConfirmAsync(plan, ct).ConfigureAwait(false);
        if (pending)
        {
            await storeState(state with { PendingTrash = [.. state.PendingTrash, new CodebasePendingTrash(plan.Id, clean)] }).ConfigureAwait(false);
            return new CodebaseTrashResult(clean, plan.Id, false, false, "pending", $"Awaiting the person's confirmation to trash '{clean}'.");
        }
        if (!approved) { return new CodebaseTrashResult(clean, plan.Id, false, false, "denied", $"The person did not approve trashing '{clean}'."); }
        return await CompleteTrashAsync(state, clean, full, plan.Id, getCallerName(), ct).ConfigureAwait(false);
    }

    public async Task OnConfirmationResolvedAsync(ConfirmationResolved? resolved, CancellationToken ct)
    {
        if (resolved is null) { return; }
        var state = readState();
        if (state.PendingTrash.FirstOrDefault(p => string.Equals(p.PlanId, resolved.PlanId, StringComparison.Ordinal)) is not { } pending) { return; }
        var remaining = state.PendingTrash.Where(e => !string.Equals(e.PlanId, resolved.PlanId, StringComparison.Ordinal)).ToArray();
        if (resolved.Outcome != ConfirmationOutcome.Approved || state.Repository is null
            || !TryResolveConfined(state.Repository, pending.Path, out var full, out _))
        {
            await storeState(state with { PendingTrash = remaining }).ConfigureAwait(false);
            return;
        }
        if (!File.Exists(full)) { await storeState(state with { PendingTrash = remaining }).ConfigureAwait(false); return; }
        await CompleteTrashAsync(state with { PendingTrash = remaining }, pending.Path, full, pending.PlanId, resolved.Approver?.Id ?? getCallerName(), ct).ConfigureAwait(false);
    }

    private async Task<CodebaseTrashResult> CompleteTrashAsync(
        CodebaseSessionInfo state, string clean, string full, string planId, string by, CancellationToken ct)
    {
        var removed = await getPorts().DeleteFileAsync(clean, ct).ConfigureAwait(false);
        if (!removed)
        {
            try { File.Delete(full); removed = true; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return new CodebaseTrashResult(clean, planId, true, false, "failed", $"Could not remove '{clean}': {error.Message}");
            }
        }
        var treeFiles = CodebaseWorktreeOperations.ReadTreeFiles(state.Repository!, logger);
        var nextSelection = state.Selection is { Path: { } sel } && string.Equals(sel, clean, StringComparison.Ordinal)
            ? CodebaseSelection.None : (state.Selection ?? CodebaseSelection.None);
        var next = state with
        {
            TreeNodes = treeFiles,
            Selection = nextSelection,
            Revision = state.Revision + 1,
            LastAction = "trash",
            PendingTrash = [.. state.PendingTrash.Where(e => !string.Equals(e.PlanId, planId, StringComparison.Ordinal))],
        };
        await saveWithSelectionChanged(next, new CodebaseSelectionChanged(next.Selection ?? CodebaseSelection.None, by)).ConfigureAwait(false);
        return new CodebaseTrashResult(clean, planId, true, removed, removed ? "removed" : "not-removed",
            removed ? $"Trashed '{clean}' after the person approved." : $"The person approved but '{clean}' was not removed.");
    }

    private bool TryResolveConfined(string repo, string clean, out string full, out string errorMessage)
    {
        try { full = PathConfinement.ResolveUnder(repo, clean, refuseLinks: true); errorMessage = string.Empty; return true; }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            logger?.LogDebug(error, "Path {Path} outside repository {Repo}.", clean, repo);
            full = string.Empty;
            errorMessage = $"The path is outside the session's repository: {error.Message}";
            return false;
        }
    }
}
