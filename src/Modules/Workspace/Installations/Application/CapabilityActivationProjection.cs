using DigitalBrain.Graph;
using DigitalBrain.Kernel;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class CapabilityActivationProjection(
    IServiceProvider services, MarketplaceView marketplace, FeatureLoader loader, FeatureCatalog catalog, ILogger logger)
{
    private readonly CapabilityScreenActivator _helper = new(services, marketplace, loader, catalog, logger);

    public async Task ApplyAsync(string scope, CapabilityKind kind, CapabilityRef id, bool active, CancellationToken ct)
    {
        var canonical = SkillIdentityMigration.NormalizeRef(id);
        switch (kind)
        {
            case CapabilityKind.Experience:
                if (active) { await ActivateExperienceByIdAsync(scope, canonical, ct).ConfigureAwait(true); }
                else { _ = await DeactivateExperienceAsync(scope, canonical.Key, null, null, null, ct).ConfigureAwait(true); }
                break;
            case CapabilityKind.Skill:
                await ApplySkillAsync(scope, canonical, active, ct).ConfigureAwait(true);
                break;
            case CapabilityKind.App when active:
                await ApplyAppAsync(scope, id, ct).ConfigureAwait(true);
                break;
        }
    }

    public async Task<ExperienceInstallOutcome> ActivateExperienceAsync(
        string scope, ExperienceBundle bundle, IBehaviorHost? behaviorHost,
        Func<string, ISkill?>? skillResolver, IResonanceField? resonance, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        var expId = bundle.Manifest.ExperienceId;
        ArgumentException.ThrowIfNullOrWhiteSpace(expId);
        List<string> mountedScripts = [], activatedScreens = [], seededRuleIds = [];
        var host = behaviorHost ?? _helper.Resolve<IBehaviorHost>(scope, "behavior.host", IBehaviorHost.DefaultKey);
        try
        {
            await MountExperiencePartsAsync(scope, bundle, expId, host, skillResolver, resonance, mountedScripts, activatedScreens, seededRuleIds, ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException)
        {
            await RollbackScriptsAsync(host, mountedScripts, ct).ConfigureAwait(true);
            return ExperienceInstallOutcome.Refused(expId, error.Message);
        }
        return ExperienceInstallOutcome.Installed(expId, bundle.ComputeSha256(), [.. mountedScripts], [.. activatedScreens], [.. seededRuleIds]);
    }

    public async Task<bool> DeactivateExperienceAsync(
        string scope, string experienceId, InstalledExperienceRecord? record,
        IBehaviorHost? behaviorHost, IResonanceField? resonance, CancellationToken ct)
    {
        var normalizedId = experienceId.Trim();
        var host = behaviorHost ?? _helper.Resolve<IBehaviorHost>(scope, "behavior.host", IBehaviorHost.DefaultKey);
        var scriptIds = await CollectAndUnmountExperienceScriptsAsync(host, normalizedId, record?.MountedScripts, ct).ConfigureAwait(true);
        var memoryRemoved = await DeleteMemoryRulesAsync(scope, [$"experience:{normalizedId}"], record?.SeededRuleIds, ct).ConfigureAwait(true);
        var screensRemoved = await DeletePublishedScreensAsync(scope, record?.ActivatedScreens, record?.Publisher, null, ct).ConfigureAwait(true);
        await _helper.InhibitResonanceAsync(scope, normalizedId, scriptIds.Ids, resonance, ct).ConfigureAwait(true);
        return scriptIds.Removed || memoryRemoved || screensRemoved || record is not null;
    }

    internal Task ActivateSkillScreenAsync(string scope, SkillBundle bundle, string screenKey, CancellationToken ct)
        => _helper.ActivateScreenAsync(scope, screenKey, bundle.Manifest.Publisher, bundle.Manifest.Version,
            bundle.Manifest.Summary, bundle.Manifest.Icon, bundle.Manifest.Category, "Skill", bundle.Manifest.Title, ct);

    internal static string MatchFeatureForScript(ExperienceFeatureFile[]? features, string scriptId)
    {
        if (features is not { Length: > 0 }) { return string.Empty; }
        var baseName = scriptId.Contains('/', StringComparison.Ordinal) ? scriptId[(scriptId.LastIndexOf('/') + 1)..] : scriptId;
        var expected = baseName + ".feature";
        var exact = Array.Find(features, f => string.Equals(Path.GetFileName(f.Path), expected, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Path, expected, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) { return exact.Content ?? string.Empty; }
        return Array.Find(features, f => Path.GetFileNameWithoutExtension(f.Path).Contains(baseName, StringComparison.OrdinalIgnoreCase))?.Content
            ?? features[0].Content ?? string.Empty;
    }

    private async Task MountExperiencePartsAsync(
        string scope, ExperienceBundle bundle, string expId, IBehaviorHost? host, Func<string, ISkill?>? skillResolver,
        IResonanceField? resonance, List<string> mountedScripts, List<string> activatedScreens, List<string> seededRuleIds, CancellationToken ct)
    {
        foreach (var script in bundle.Scripts ?? [])
        {
            if (string.IsNullOrWhiteSpace(script.ScriptId)) { continue; }
            var src = script.Source ?? string.Empty;
            var sha = CanonicalSha256.Hex(src);
            if (!string.IsNullOrWhiteSpace(script.Sha256) && !string.Equals(script.Sha256, sha, StringComparison.OrdinalIgnoreCase))
            { throw new InvalidDataException($"Script '{script.ScriptId}' digest did not match its source."); }
            if (host is not null && await host.Mount(script.ScriptId, src, sha, experienceId: expId, ct: ct).WaitAsync(ct).ConfigureAwait(true) is { Succeeded: false } mount)
            { throw new InvalidOperationException($"Could not mount script '{script.ScriptId}': {(mount.Errors.Length > 0 ? string.Join("; ", mount.Errors) : "Behavior mount failed.")}"); }
            mountedScripts.Add(script.ScriptId);
            await TrySyncSkillAsync(skillResolver?.Invoke(script.ScriptId), bundle, src, MatchFeatureForScript(bundle.FeatureFiles, script.ScriptId), sha, ct).ConfigureAwait(true);
        }
        foreach (var rawKey in bundle.ScreenAppKeys ?? [])
        {
            if (rawKey?.Trim() is { Length: > 0 } key)
            {
                await _helper.ActivateScreenAsync(scope, key, bundle.Manifest.Publisher, bundle.Manifest.Version,
                    bundle.Manifest.Summary, bundle.Manifest.Icon, bundle.Manifest.Category, "Experience", bundle.Manifest.Title, ct).ConfigureAwait(true);
                activatedScreens.Add(key);
            }
        }
        await SeedRulesListAsync(scope, $"experience:{expId}", bundle.OwnerRules, seededRuleIds, ct).ConfigureAwait(true);
        await _helper.SeedResonanceAsync(scope, expId, bundle, resonance, ct).ConfigureAwait(true);
    }

    private async Task ApplySkillAsync(string scope, CapabilityRef id, bool active, CancellationToken ct)
    {
        var host = _helper.Resolve<IBehaviorHost>(scope, "behavior.host", IBehaviorHost.DefaultKey);
        var overlayAnchor = $"skill:{id.Key}";
        var bundle = await marketplace.ReadSkill(id.Key, ct).ConfigureAwait(true);
        if (!active) { await DeactivateSkillAsync(scope, id, host, overlayAnchor, bundle, ct).ConfigureAwait(true); return; }
        if (bundle is not null) { await ActivateSkillAsync(scope, id, host, overlayAnchor, bundle, ct).ConfigureAwait(true); }
        if (_helper.Resolve<ISkill>(scope, "workspace.skill", IScriptCursor.Name(id.Slug)) is { } skill && host is not null)
        {
            var snap = await skill.Read(ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(snap.Sha256)) { _ = await host.ListMounted(ct).WaitAsync(ct).ConfigureAwait(true); }
        }
    }

    private async Task ActivateSkillAsync(string scope, CapabilityRef id, IBehaviorHost? host, string overlayAnchor, SkillBundle bundle, CancellationToken ct)
    {
        if (host is not null)
        {
            foreach (var script in bundle.Scripts ?? [])
            {
                if (string.IsNullOrWhiteSpace(script.ScriptId)) { continue; }
                try { _ = await host.Mount(script.ScriptId, script.Source ?? string.Empty, CanonicalSha256.Hex(script.Source ?? string.Empty), experienceId: overlayAnchor, ct: ct).WaitAsync(ct).ConfigureAwait(true); }
                catch (Exception error) when (error is not OperationCanceledException) { WarnOptionalNeuron(logger, error, script.ScriptId); }
            }
        }
        foreach (var rawKey in bundle.Manifest.ScreenAppKeys ?? []) { if (rawKey?.Trim() is { Length: > 0 } k) { await ActivateSkillScreenAsync(scope, bundle, k, ct).ConfigureAwait(true); } }
        var memScopes = string.Equals(id.Key, SkillIdentityMigration.SoftwareEngineeringSkillId, StringComparison.OrdinalIgnoreCase)
            ? new[] { overlayAnchor, "experience:software-engineering" } : [overlayAnchor];
        foreach (var memScope in memScopes) { await SeedRulesListAsync(scope, memScope, bundle.OwnerRules, null, ct).ConfigureAwait(true); }
    }

    private async Task DeactivateSkillAsync(string scope, CapabilityRef id, IBehaviorHost? host, string overlayAnchor, SkillBundle? bundle, CancellationToken ct)
    {
        var scripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id.Slug };
        foreach (var s in bundle?.Scripts ?? []) { if (!string.IsNullOrWhiteSpace(s.ScriptId)) { scripts.Add(s.ScriptId.Trim()); } }
        scripts.UnionWith((await CollectAndUnmountExperienceScriptsAsync(host, overlayAnchor, scripts, ct).ConfigureAwait(true)).Ids);
        var memScopes = string.Equals(id.Key, SkillIdentityMigration.SoftwareEngineeringSkillId, StringComparison.OrdinalIgnoreCase)
            ? new[] { overlayAnchor, $"experience:{id.Key}", "experience:software-engineering" } : [overlayAnchor, $"experience:{id.Key}"];
        _ = await DeleteMemoryRulesAsync(scope, memScopes, null, ct).ConfigureAwait(true);
        _ = await DeletePublishedScreensAsync(scope, bundle?.Manifest?.ScreenAppKeys, bundle?.Manifest?.Publisher, ShippedApps.Publisher, ct).ConfigureAwait(true);
        await InhibitSkillOverlayAsync(scope, id, overlayAnchor, scripts, bundle, ct).ConfigureAwait(true);
    }

    private async Task InhibitSkillOverlayAsync(string scope, CapabilityRef id, string overlayAnchor, HashSet<string> scripts, SkillBundle? bundle, CancellationToken ct)
    {
        var knots = new HashSet<string>(StringComparer.Ordinal) { overlayAnchor, $"skill:{id.Slug}" };
        foreach (var s in scripts) { knots.Add($"skill:{s}"); }
        foreach (var z in bundle?.Expertise?.Zettels ?? []) { if (!string.IsNullOrWhiteSpace(z.KnotId)) { knots.Add(z.KnotId); } }
        foreach (var r in bundle?.Expertise?.Rules ?? []) { if (!string.IsNullOrWhiteSpace(r.RuleId)) { knots.Add(r.RuleId); } }
        if (_helper.Resolve<IDecisionGate>(scope, "ai.decision-gate", IDecisionGate.DefaultKey) is { } gate)
        {
            try { await gate.RemoveSkillHeadAsync(id.Key, ct).WaitAsync(ct).ConfigureAwait(true); }
            catch (Exception err) when (err is not OperationCanceledException) { WarnRollbackUnmount(logger, err); }
        }
        if (_helper.Resolve<IResonanceField>(scope, "ai.resonance", IResonanceField.DefaultKey) is { } res && knots.Count > 0)
        {
            try { _ = await res.Inhibit(new($"skill:uninstall:{id.Slug}", [.. knots], -1.0f, $"Skill '{id.Key}' uninstalled."), ct).WaitAsync(ct).ConfigureAwait(true); }
            catch (Exception err) when (err is not OperationCanceledException) { WarnResonanceUninstall(logger, err); }
        }
    }

    private async Task ActivateExperienceByIdAsync(string scope, CapabilityRef id, CancellationToken ct)
    {
        if (await marketplace.ReadExperience(id.Key, ct).ConfigureAwait(true) is not { } bundle) { return; }
        var outcome = await ActivateExperienceAsync(scope, bundle, null, null, null, ct).ConfigureAwait(true);
        if (!outcome.Ok) { throw new InvalidOperationException(outcome.Message ?? $"Experience '{id.Key}' could not be activated."); }
    }

    private async Task ApplyAppAsync(string scope, CapabilityRef id, CancellationToken ct)
    {
        if (services.GetService<IKernel>() is not { } kernel) { return; }
        try { await kernel.LoadFeature(scope, new Feature(id.Slug, "0.0.0", id.Publisher), [], ct).WaitAsync(ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { WarnFeatureProjection(logger, error, id.Key); }
    }

    private async Task TrySyncSkillAsync(ISkill? skill, ExperienceBundle bundle, string source, string featureText, string sha, CancellationToken ct)
    {
        if (skill is null) { return; }
        try { await skill.SyncInstalled(new(bundle.Manifest.Title, bundle.Manifest.Summary, source, featureText, sha, bundle.RequiredContracts ?? []), ct).WaitAsync(ct).ConfigureAwait(true); }
        catch (Exception err) when (err is not OperationCanceledException) { WarnSkillSync(logger, err); }
    }

    private async Task RollbackScriptsAsync(IBehaviorHost? host, List<string> mountedScripts, CancellationToken ct)
    {
        if (host is null) { return; }
        foreach (var id in mountedScripts)
        {
            try { await host.Unmount(id, ct).WaitAsync(ct).ConfigureAwait(true); }
            catch (Exception err) when (err is not OperationCanceledException) { WarnRollbackUnmount(logger, err); }
        }
    }

    private async Task<(HashSet<string> Ids, bool Removed)> CollectAndUnmountExperienceScriptsAsync(
        IBehaviorHost? host, string experienceId, IEnumerable<string>? extraIds, CancellationToken ct)
    {
        var ids = new HashSet<string>(extraIds ?? [], StringComparer.OrdinalIgnoreCase);
        var removed = false;
        if (host is null) { return (ids, false); }
        try
        {
            foreach (var item in await host.ListMounted(ct).WaitAsync(ct).ConfigureAwait(true))
            { if (string.Equals(item.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase)) { ids.Add(item.ScriptId); } }
            foreach (var id in ids) { if (await host.Unmount(id, ct).WaitAsync(ct).ConfigureAwait(true)) { removed = true; } }
        }
        catch (Exception err) when (err is not OperationCanceledException) { WarnRollbackUnmount(logger, err); }
        return (ids, removed);
    }

    private async Task SeedRulesListAsync(string scope, string memScope, ExperienceOwnerRule[]? rules, List<string>? seededRuleIds, CancellationToken ct)
    {
        if (rules is not { Length: > 0 } || _helper.Resolve<IMemory>(scope, "ai.memory", IMemory.DefaultKey) is not { } memory) { return; }
        foreach (var old in await memory.ListRules(memScope, ct).WaitAsync(ct).ConfigureAwait(true)) { await memory.Delete(old.Id, ct).WaitAsync(ct).ConfigureAwait(true); }
        foreach (var r in rules)
        {
            if (string.IsNullOrWhiteSpace(r.Subject) || string.IsNullOrWhiteSpace(r.RuleText)) { continue; }
            var saved = await memory.RememberRule(r.Subject.Trim(), r.RuleText.Trim(), scope: memScope, importance: Math.Clamp(r.Importance, 1, 10)).WaitAsync(ct).ConfigureAwait(true);
            seededRuleIds?.Add(saved.Id);
        }
    }

    private async Task<bool> DeleteMemoryRulesAsync(string scope, string[] memScopes, IEnumerable<string>? extraIds, CancellationToken ct)
    {
        if (_helper.Resolve<IMemory>(scope, "ai.memory", IMemory.DefaultKey) is not { } memory) { return false; }
        var removed = false;
        try
        {
            var ids = new HashSet<string>(extraIds ?? [], StringComparer.Ordinal);
            foreach (var ms in memScopes) { foreach (var r in await memory.ListRules(ms, ct).WaitAsync(ct).ConfigureAwait(true)) { ids.Add(r.Id); } }
            foreach (var id in ids) { if (await memory.Delete(id, ct).WaitAsync(ct).ConfigureAwait(true)) { removed = true; } }
        }
        catch (Exception err) when (err is not OperationCanceledException) { WarnMemoryOptional(logger, err); }
        return removed;
    }

    private async Task<bool> DeletePublishedScreensAsync(string scope, string[]? screenKeys, string? pub1, string? pub2, CancellationToken ct)
    {
        var removed = false;
        foreach (var raw in screenKeys ?? [])
        {
            var key = raw?.Trim();
            if (string.IsNullOrWhiteSpace(key) || ShippedApps.Roots.Contains(key)) { continue; }
            var existing = await _helper.ReadAppAsync(scope, key, ct).ConfigureAwait(true);
            if (existing.Origin is { Publisher: var p } && (string.Equals(p, pub1, StringComparison.OrdinalIgnoreCase) || string.Equals(p, pub2, StringComparison.OrdinalIgnoreCase)))
            { await _helper.DeleteAppAsync(scope, key, ct).ConfigureAwait(true); removed = true; }
        }
        return removed;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional runtime port unavailable while projecting {Port}.")]
    private static partial void WarnOptionalNeuron(ILogger logger, Exception error, string port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skill registry neuron is optional in minimal test hosts.")]
    private static partial void WarnSkillSync(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to unmount script during Experience install rollback.")]
    private static partial void WarnRollbackUnmount(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Memory neuron is optional in minimal test hosts.")]
    private static partial void WarnMemoryOptional(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Resonance field neuron is optional in minimal test hosts during Experience uninstall.")]
    private static partial void WarnResonanceUninstall(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Feature projection failed for app '{App}'.")]
    private static partial void WarnFeatureProjection(ILogger logger, Exception error, string app);
}
