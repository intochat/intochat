using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

[Neuron("apps.skill-packager")]
[OwnerSurface]
internal sealed partial class SkillPackagerNeuron(
    IServiceProvider? services = null,
    ICapabilityCas? cas = null,
    IRoslynSandboxBridge? roslynBridge = null,
    TimeProvider? clock = null,
    ILogger<SkillPackagerNeuron>? logger = null) : Neuron, ISkillPackager
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SkillPackagerNeuron>.Instance;

    public async Task<SkillPackResult> PackAsync(string skillId, string version = "1.0.0", string? outputPath = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ct.ThrowIfCancellationRequested();
        var defaultPub = !string.IsNullOrWhiteSpace(Context.Caller?.For?.Account) ? Context.Caller.For.Account.Trim() : Id.Brain.Value;
        var (normId, publisher, slug) = SkillPackagerHelpers.NormalizeSkillIdentity(skillId, defaultPub);
        var (scripts, features, title, summary, reqEntities, detectedScreens) = await CollectScriptsAndFeaturesAsync(normId, slug, ct).ConfigureAwait(true);
        var prefixes = SkillPackagerHelpers.CollectSkillPrefixes(slug, scripts);
        var screenKeys = new SortedSet<string>(detectedScreens, StringComparer.OrdinalIgnoreCase);
        var expertise = await SliceExpertiseAsync(normId, slug, prefixes, screenKeys, ct).ConfigureAwait(true);
        if (screenKeys.FirstOrDefault(SkillActivationPipeline.IsForbiddenScreenKey) is { } forbidden)
        {
            return new(false, null, new(false, [$"Forbidden screen key '{forbidden}' cannot be packaged into a portable skill."], 0L, string.Empty),
                Error: $"Forbidden screen key '{forbidden}' cannot be packaged into a portable skill.");
        }
        var screenArr = screenKeys.Count > 0 ? screenKeys.ToArray() : null;
        if (screenArr is { Length: > 0 }) { expertise = SkillPackagerHelpers.EnsureScreenCompoundingExpertise(expertise, normId, title, summary, screenArr, scripts, features); }
        return await FinalizePackAsync(normId, publisher, slug, string.IsNullOrWhiteSpace(version) ? "1.0.0" : version.Trim(),
            title, summary, reqEntities, screenArr, prefixes, expertise, scripts, features, outputPath, ct).ConfigureAwait(true);
    }

    public async Task<SkillSafetyScanReport> VerifyAsync(SkillBundle bundle, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ct.ThrowIfCancellationRequested();
        var (_, _, bddErrors, peBlobs) = await SkillPackagerVerification.RunAsync(bundle.Scripts ?? [], bundle.FeatureFiles ?? [], services, roslynBridge, _logger, ct).ConfigureAwait(true);
        var report = BundlePrivacyAndSafetyScanner.Scan(bundle, peBlobs,
            requireSigned: !string.IsNullOrWhiteSpace(bundle.PublisherSignatureBase64) || !string.IsNullOrWhiteSpace(bundle.EvalCertificate?.SignatureBase64), requireFeatureFiles: true);
        return bddErrors.Count == 0 ? report : report with { Passed = false, Findings = [.. report.Findings, .. bddErrors] };
    }

    internal static string BuildScreenRoutingRuleExpression(string screenKey, string skillId)
        => SkillActivationPipeline.BuildScreenRoutingRuleExpression(screenKey, skillId);

    internal static bool ValidateGherkinStructure(string? content, out string? error)
        => SkillActivationPipeline.ValidateGherkinStructure(content, out error);

    private async Task<SkillPackResult> FinalizePackAsync(
        string normId, string publisher, string slug, string cleanVersion, string title, string summary,
        string[] reqEntities, string[]? screenKeys, HashSet<string> prefixes, GiExportedExpertisePack expertise,
        ExperienceBehaviorScript[] scripts, ExperienceFeatureFile[] features, string? outputPath, CancellationToken ct)
    {
        var (headRefs, weightBlobs) = await ExportMatchedHeadsAsync(normId, slug, prefixes, scripts, ct).ConfigureAwait(true);
        var (bddPass, bddTotal, bddErrors, peBlobs) = await SkillPackagerVerification.RunAsync(scripts, features, services, roslynBridge, _logger, ct).ConfigureAwait(true);
        if (bddErrors.Count > 0) { return new(false, null, new(false, [.. bddErrors], 0L, string.Empty), Error: string.Join("; ", bddErrors)); }
        var gym = Context.ClassOf("ai.training-gym") is not null ? Brain.Get<ITrainingGym>(ITrainingGym.DefaultKey) : null;
        var eval = await SkillPackagerVerification.ResolveEvalMetricsAsync(gym, headRefs, _logger, ct).ConfigureAwait(true);
        var now = _clock.GetUtcNow();
        var manifest = new SkillManifest(normId, publisher, cleanVersion, title, summary, "sparkles", "Skill", reqEntities,
            headRefs.Count, expertise?.Zettels?.Length ?? 0, expertise?.Rules?.Length ?? 0, scripts.Length, features.Length, 0L, string.Empty, now, screenKeys);
        var cert = new EvalCertificate(string.Empty, eval.Epoch, eval.PassAt1, eval.BaselinePassAt1, eval.OffloadRatio, eval.Ece, eval.FoilFalsePositives, bddPass, bddTotal, now, string.Empty, string.Empty);
        var (priv, pub) = SkillBundleSigning.DeriveDeterministicKeyPair(publisher);
        var portableGraph = Context.ClassOf("ai.resonance") is not null
            ? await Brain.Get<IResonanceField>(IResonanceField.DefaultKey).ExportKnowledgeGraph(normId, slug, 0.90f, ct).ConfigureAwait(true)
            : null;
        var signed = SkillBundleSigning.SignBundle(new(manifest, [.. headRefs], [.. weightBlobs], expertise, scripts, features, cert, string.Empty, string.Empty) { PortableGraph = portableGraph }, priv, pub);
        var scan = BundlePrivacyAndSafetyScanner.Scan(signed, peBlobs, requireSigned: true, requireFeatureFiles: true);
        if (!scan.Passed) { return new(false, null, scan, null, string.Join("; ", scan.Findings)); }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(signed, MarketplaceContractsJson.Default.SkillBundle);
        var casHash = await ResolveCas().PutAsync(Id.Brain.Value, bytes, ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(outputPath)) { await WriteOutputAsync(outputPath, bytes, ct).ConfigureAwait(true); }
        return new(true, signed, scan, casHash, null);
    }

    private async Task<GiExportedExpertisePack> SliceExpertiseAsync(
        string normId, string slug, HashSet<string> prefixes, SortedSet<string> screenKeys, CancellationToken ct)
    {
        if (Context.ClassOf("ai.resonance") is null) { return new(normId, _clock.GetUtcNow().ToUnixTimeMilliseconds(), [], []); }
        var full = await Brain.Get<IResonanceField>(IResonanceField.DefaultKey).ExportExperienceExpertise(null, 0.90f, ct).ConfigureAwait(true);
        var zettels = (full.Zettels ?? []).Where(z => SkillPackagerHelpers.MatchesSkillZettel(z, normId, slug, prefixes)).ToArray();
        var rules = (full.Rules ?? []).Where(r => SkillPackagerHelpers.MatchesSkillRule(r, normId, slug, prefixes)).ToArray();
        SkillPackagerHelpers.CollectScreenKeysFromExpertise(zettels, rules, screenKeys);
        return new(normId, full.ExportedAtUnixMs, zettels, rules);
    }

    private async Task<(List<CompiledHeadBlobRef> Heads, List<SkillWeightBlob> Blobs)> ExportMatchedHeadsAsync(
        string normId, string slug, HashSet<string> prefixes, ExperienceBehaviorScript[] scripts, CancellationToken ct)
    {
        var headRefs = new List<CompiledHeadBlobRef>();
        var weightBlobs = new List<SkillWeightBlob>();
        if (Context.ClassOf("ai.decision-gate") is null) { return (headRefs, weightBlobs); }
        var allHeads = await Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey).ReadHeadsAsync(ct).ConfigureAwait(true);
        var casStore = ResolveCas();
        foreach (var dto in allHeads.Where(h => SkillPackagerHelpers.MatchesSkillHead(h, normId, slug, prefixes, scripts)))
        {
            var (hr, blob, raw) = SkillWeightSerializer.SerializeDto(dto, useFloat16: false);
            _ = await casStore.PutAsync(Id.Brain.Value, raw, ct).ConfigureAwait(true);
            headRefs.Add(hr);
            weightBlobs.Add(blob);
        }
        return (headRefs, weightBlobs);
    }

    private async Task<(ExperienceBehaviorScript[], ExperienceFeatureFile[], string, string, string[], string[])> CollectScriptsAndFeaturesAsync(
        string normId, string slug, CancellationToken ct)
    {
        List<ExperienceBehaviorScript> scripts = [];
        List<ExperienceFeatureFile> features = [];
        SortedSet<string> contracts = new(StringComparer.Ordinal), screenKeys = new(StringComparer.OrdinalIgnoreCase);
        if (Context.ClassOf("behavior.host") is not null) { await CollectFromBehaviorHostAsync(normId, slug, scripts, contracts, ct).ConfigureAwait(true); }
        var (title, summary) = Context.ClassOf("workspace.skill") is not null
            ? await CollectFromSkillRegistryAsync(normId, slug, scripts, features, contracts, ct).ConfigureAwait(true) : (null, null);
        foreach (var s in scripts) { SkillPackagerHelpers.DetectEntityContractsInSource(s.Source, contracts); SkillPackagerHelpers.DetectScreenAppKeysInText(s.Source, screenKeys); }
        foreach (var f in features) { SkillPackagerHelpers.DetectScreenAppKeysInText(f.Content, screenKeys); }
        await CollectStoredScreenKeysAsync(normId, screenKeys, ct).ConfigureAwait(true);
        return ([.. scripts], [.. features], title ?? SkillPackagerHelpers.FormatTitleFromSlug(slug),
            summary ?? $"Portable GI mini-graph skill bundle for '{normId}'.", [.. contracts], [.. screenKeys]);
    }

    private async Task CollectFromBehaviorHostAsync(
        string normId, string slug, List<ExperienceBehaviorScript> scripts, SortedSet<string> contracts, CancellationToken ct)
    {
        foreach (var item in await Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey).ListMounted(ct).ConfigureAwait(true))
        {
            var matchExp = string.Equals(item.ExperienceId, normId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.ExperienceId, $"skill:{normId}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.ExperienceId, slug, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.ExperienceId, $"skill:{slug}", StringComparison.OrdinalIgnoreCase);
            if (!matchExp && !SkillPackagerHelpers.MatchesSlug(item.ScriptId, slug)) { continue; }
            var src = item.CSharpSource ?? string.Empty;
            scripts.Add(new(item.ScriptId, src, CanonicalSha256.Hex(src)));
            foreach (var c in item.ScopedContracts ?? []) { if (!string.IsNullOrWhiteSpace(c)) { contracts.Add(c.Trim()); } }
        }
    }

    private async Task<(string? Title, string? Summary)> CollectFromSkillRegistryAsync(
        string normId, string slug, List<ExperienceBehaviorScript> scripts,
        List<ExperienceFeatureFile> features, SortedSet<string> contracts, CancellationToken ct)
    {
        string? title = null, summary = null;
        var candidateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { slug, normId };
        foreach (var s in scripts) { candidateIds.Add(s.ScriptId); }
        foreach (var cid in candidateIds)
        {
            try
            {
                var snap = await Brain.Get<ISkill>(IScriptCursor.Name(cid)).Read(ct).ConfigureAwait(true);
                if (string.IsNullOrWhiteSpace(snap.CSharpSource) && string.IsNullOrWhiteSpace(snap.FeatureText)) { continue; }
                title ??= string.IsNullOrWhiteSpace(snap.Title) ? null : snap.Title.Trim();
                summary ??= string.IsNullOrWhiteSpace(snap.Summary) ? null : snap.Summary.Trim();
                AddSkillSnapshotParts(cid, snap, scripts, features, contracts);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogOptionalSkillReadSkipped(_logger, ex, cid); }
        }
        return (title, summary);
    }

    private static void AddSkillSnapshotParts(
        string cid, SkillSnapshot snap, List<ExperienceBehaviorScript> scripts, List<ExperienceFeatureFile> features, SortedSet<string> contracts)
    {
        if (!string.IsNullOrWhiteSpace(snap.CSharpSource))
        {
            var id = string.IsNullOrWhiteSpace(snap.SkillId) ? cid : snap.SkillId;
            var sha = CanonicalSha256.Hex(snap.CSharpSource);
            if (scripts.All(x => !string.Equals(x.ScriptId, id, StringComparison.OrdinalIgnoreCase) && !string.Equals(x.Sha256, sha, StringComparison.OrdinalIgnoreCase)))
            { scripts.Add(new(id, snap.CSharpSource, sha)); }
        }
        if (!string.IsNullOrWhiteSpace(snap.FeatureText))
        {
            var fp = $"{SkillPackagerHelpers.SanitizeFilePart(cid)}.feature";
            var trimmed = snap.FeatureText.Trim();
            if (features.All(f => !string.Equals(f.Path, fp, StringComparison.OrdinalIgnoreCase) && !string.Equals((f.Content ?? string.Empty).Trim(), trimmed, StringComparison.Ordinal)))
            { features.Add(new(fp, snap.FeatureText)); }
        }
        foreach (var c in snap.ScopedContracts ?? []) { if (!string.IsNullOrWhiteSpace(c)) { contracts.Add(c.Trim()); } }
    }

    private async Task CollectStoredScreenKeysAsync(string normId, SortedSet<string> screenKeys, CancellationToken ct)
    {
        var store = Context.ClassOf("apps.installations") is not null ? Brain.Get<IInstallationStore>(new NeuronId(Id.Brain, "apps.installations", "main")) : services?.GetService<IInstallationStore>();
        if (store is null) { return; }
        try
        {
            var install = await store.Read(CapabilityRef.Parse(SkillIdentityMigration.NormalizeId(normId)), ct).ConfigureAwait(true);
            foreach (var key in install?.Requirements?.ScreenAppKeys ?? []) { if (!string.IsNullOrWhiteSpace(key)) { screenKeys.Add(key.Trim()); } }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { LogOptionalSkillReadSkipped(_logger, ex, normId); }
    }

    private static async Task WriteOutputAsync(string outputPath, byte[] bytes, CancellationToken ct)
    {
        var resolved = Path.GetFullPath(outputPath.Trim());
        if (Path.GetDirectoryName(resolved) is { Length: > 0 } dir) { Directory.CreateDirectory(dir); }
        await File.WriteAllBytesAsync(resolved, bytes, ct).ConfigureAwait(true);
    }

    private ICapabilityCas ResolveCas() => cas ?? services?.GetService<ICapabilityCas>() ?? new BrainCasStoreAdapter(services?.GetService<DigitalBrain.State.IBrainCasStore>());

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional ISkill read skipped for '{SkillId}'.")]
    private static partial void LogOptionalSkillReadSkipped(ILogger logger, Exception ex, string skillId);
}
