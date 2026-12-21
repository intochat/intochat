using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed partial class InoWorkbenchNeuron
{
    public async Task<InoDelegatedMissionResult> DelegateMission(
        string goal, string targetExperience = "software-engineering", string conversationId = "main", CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        var target = WorkbenchTextAndGitHelpers.NormalizeTargetExperience(targetExperience);
        var convId = ConversationId.TryParse(WorkbenchTextAndGitHelpers.NormalizeConversationId(conversationId), out var p) ? p : ConversationId.Parse("main");
        var entryId = new EntryId($"delegated-{Guid.NewGuid():N}"[..22]);
        await WorkbenchNeuronHelpers.TrySeedDefaultBehaviorsAsync(Id.Brain, Brain, c => Context.ClassOf(c) is not null, edge, services, logger, ct).ConfigureAwait(true);
        var (routedText, summary) = await BuildDelegatedMissionPayloadAsync(goal.Trim(), target, convId.Value, ct).ConfigureAwait(true);
        await Publish(new ExperienceRequestRouted(convId, entryId, target, routedText)).ConfigureAwait(true);
        return new InoDelegatedMissionResult(true, target, convId.Value, entryId.Value, summary);
    }

    private async Task<(string RoutedText, string Summary)> BuildDelegatedMissionPayloadAsync(string goal, string target, string convId, CancellationToken ct)
    {
        var probe = services?.GetService<IToolEnvironmentProbe>();
        var roots = probe is not null ? (await probe.ProbeAsync(Id.Brain.Value, ct).ConfigureAwait(true)).ConsentedRoots : [];
        var leaseRoots = services?.GetService<ISessionRootLease>()?.GetActiveRoots(Id.Brain.Value, convId) ?? [];
        var allRoots = roots.Concat(leaseRoots).Where(static r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (HasGitCheckout(State.DefaultRepositoryPath, allRoots)) { return (goal, $"Delegated mission to @{target} on conversation '{convId}'."); }

        var modeTag = allRoots.Length > 0
            ? $"[WorkspaceMode: non-git consented-folder; roots={string.Join(", ", allRoots)}; use fs_read/fs_glob/fs_grep/fs_edit/os_shell_run instead of git worktrees]"
            : "[WorkspaceMode: non-git read-only; prompt owner for folder consent when accessing local paths]";
        var summary = allRoots.Length > 0
            ? $"Delegated non-git mission to @{target} in consented folder mode on '{convId}'."
            : $"Delegated non-git mission to @{target} in read-only mode on '{convId}'.";
        return ($"{goal}\n{modeTag}", summary);
    }

    private static bool HasGitCheckout(string? repoPath, string[] consentedRoots)
    {
        if (!string.IsNullOrWhiteSpace(repoPath) && Directory.Exists(repoPath)) { return HasGitMarker(repoPath); }
        if (consentedRoots.Length > 0) { return consentedRoots.Any(HasGitMarker); }
        for (var cwd = new DirectoryInfo(Environment.CurrentDirectory); cwd is not null; cwd = cwd.Parent)
        {
            if (HasGitMarker(cwd.FullName)) { return true; }
        }

        return false;
    }

    private static bool HasGitMarker(string path)
        => Directory.Exists(Path.Combine(path, ".git")) || File.Exists(Path.Combine(path, ".git"));
}
