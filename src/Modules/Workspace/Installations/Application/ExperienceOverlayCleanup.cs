using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class ExperienceOverlayCleanup(CapabilityScreenActivator helper, ILogger logger)
{
    public async Task TrySyncSkillAsync(ISkill? skill, ExperienceBundle bundle, string source, string featureText, string sha, CancellationToken ct)
    {
        if (skill is null) { return; }
        try { await skill.SyncInstalled(new(bundle.Manifest.Title, bundle.Manifest.Summary, source, featureText, sha, bundle.RequiredContracts ?? []), ct).WaitAsync(ct).ConfigureAwait(false); }
        catch (Exception err) when (err is not OperationCanceledException) { WarnSkillSync(logger, err); }
    }

    public async Task RollbackScriptsAsync(IBehaviorHost? host, List<string> mountedScripts, CancellationToken ct)
    {
        if (host is null) { return; }
        foreach (var id in mountedScripts)
        {
            try { await host.Unmount(id, ct).WaitAsync(ct).ConfigureAwait(false); }
            catch (Exception err) when (err is not OperationCanceledException) { WarnRollbackUnmount(logger, err); }
        }
    }

    public async Task<(HashSet<string> Ids, bool Removed)> CollectAndUnmountExperienceScriptsAsync(
        IBehaviorHost? host, string experienceId, IEnumerable<string>? extraIds, CancellationToken ct)
    {
        var ids = new HashSet<string>(extraIds ?? [], StringComparer.OrdinalIgnoreCase);
        var removed = false;
        if (host is null) { return (ids, false); }
        try
        {
            foreach (var item in await host.ListMounted(ct).WaitAsync(ct).ConfigureAwait(false))
            { if (string.Equals(item.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase)) { ids.Add(item.ScriptId); } }
            foreach (var id in ids) { if (await host.Unmount(id, ct).WaitAsync(ct).ConfigureAwait(false)) { removed = true; } }
        }
        catch (Exception err) when (err is not OperationCanceledException) { WarnRollbackUnmount(logger, err); }
        return (ids, removed);
    }

    public async Task SeedRulesListAsync(string scope, string memScope, ExperienceOwnerRule[]? rules, List<string>? seededRuleIds, CancellationToken ct)
    {
        if (rules is not { Length: > 0 } || helper.Resolve<IMemory>(scope, "ai.memory", IMemory.DefaultKey) is not { } memory) { return; }
        foreach (var old in await memory.ListRules(memScope, ct).WaitAsync(ct).ConfigureAwait(false)) { await memory.Delete(old.Id, ct).WaitAsync(ct).ConfigureAwait(false); }
        foreach (var r in rules)
        {
            if (string.IsNullOrWhiteSpace(r.Subject) || string.IsNullOrWhiteSpace(r.RuleText)) { continue; }
            var saved = await memory.RememberRule(r.Subject.Trim(), r.RuleText.Trim(), scope: memScope, importance: Math.Clamp(r.Importance, 1, 10)).WaitAsync(ct).ConfigureAwait(false);
            seededRuleIds?.Add(saved.Id);
        }
    }

    public async Task<bool> DeleteMemoryRulesAsync(string scope, string[] memScopes, IEnumerable<string>? extraIds, CancellationToken ct)
    {
        if (helper.Resolve<IMemory>(scope, "ai.memory", IMemory.DefaultKey) is not { } memory) { return false; }
        var removed = false;
        try
        {
            var ids = new HashSet<string>(extraIds ?? [], StringComparer.Ordinal);
            foreach (var ms in memScopes) { foreach (var r in await memory.ListRules(ms, ct).WaitAsync(ct).ConfigureAwait(false)) { ids.Add(r.Id); } }
            foreach (var id in ids) { if (await memory.Delete(id, ct).WaitAsync(ct).ConfigureAwait(false)) { removed = true; } }
        }
        catch (Exception err) when (err is not OperationCanceledException) { WarnMemoryOptional(logger, err); }
        return removed;
    }

    public async Task<bool> DeletePublishedScreensAsync(string scope, string[]? screenKeys, string? pub1, string? pub2, CancellationToken ct)
    {
        var removed = false;
        foreach (var raw in screenKeys ?? [])
        {
            var key = raw?.Trim();
            if (string.IsNullOrWhiteSpace(key) || ShippedApps.Roots.Contains(key)) { continue; }
            var existing = await helper.ReadAppAsync(scope, key, ct).ConfigureAwait(false);
            if (existing.Origin is { Publisher: var p } && (string.Equals(p, pub1, StringComparison.OrdinalIgnoreCase) || string.Equals(p, pub2, StringComparison.OrdinalIgnoreCase)))
            { await helper.DeleteAppAsync(scope, key, ct).ConfigureAwait(false); removed = true; }
        }
        return removed;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skill registry neuron is optional in minimal test hosts.")]
    private static partial void WarnSkillSync(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to unmount script during Experience install rollback.")]
    private static partial void WarnRollbackUnmount(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Memory neuron is optional in minimal test hosts.")]
    private static partial void WarnMemoryOptional(ILogger logger, Exception exception);
}
