using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Portable <c>.intochatskill</c> packager and verifier (<c>[Neuron("apps.skill-packager")]</c>, #1048):
/// slices domain Graph B expertise, exports calibrated Venn <see cref="CompiledHeadBlobRef"/> + FP32/FP16 weight blobs,
/// verifies BDD <c>.feature</c> specs via <see cref="IRoslynSandboxBridge"/> (or deterministic structural fallback),
/// mints an Ed25519-signed <see cref="EvalCertificate"/>, enforces <see cref="BundlePrivacyAndSafetyScanner"/>
/// and <c>&lt;= 20 MiB</c> CAS limits, and refuses packaging on any leak or verification failure.
/// </summary>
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

    public async Task<SkillPackResult> PackAsync(
        string skillId,
        string version = "1.0.0",
        string? outputPath = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ct.ThrowIfCancellationRequested();

        var callerPublisher = Context.Caller?.For?.Account;
        var defaultPublisher = !string.IsNullOrWhiteSpace(callerPublisher) ? callerPublisher.Trim() : Id.Brain.Value;
        var (normalizedSkillId, publisher, slug) = NormalizeSkillIdentity(skillId, defaultPublisher);
        var cleanVersion = string.IsNullOrWhiteSpace(version) ? "1.0.0" : version.Trim();

        // 1. Collect matching C# scripts, .feature files, and declared screen app keys from IBehaviorHost, ISkill, and IInstallationStore
        //    so script domain references and namespace prefixes inform Graph B & DecisionGate scoping.
        var (scripts, features, title, summary, requiredEntities, detectedScreenKeys) = await CollectScriptsAndFeaturesAsync(normalizedSkillId, slug, ct).ConfigureAwait(true);

        // 2. Slice Graph B expertise (Zettel-Knots & counterfactual RuleExpressions) scoped strictly to this skill
        var skillPrefixes = CollectSkillPrefixes(slug, scripts);
        var screenAppKeySet = new SortedSet<string>(detectedScreenKeys, StringComparer.OrdinalIgnoreCase);
        GiExportedExpertisePack? expertise = null;
        if (Context.ClassOf("ai.resonance") is not null)
        {
            var resonance = Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
            var fullPack = await resonance.ExportExperienceExpertise(domainPrefix: null, minQualityScore: 0.90f, ct: ct).ConfigureAwait(true);
            var scopedZettels = (fullPack.Zettels ?? [])
                .Where(z => MatchesSkillZettel(z, normalizedSkillId, slug, skillPrefixes))
                .ToArray();
            var scopedRules = (fullPack.Rules ?? [])
                .Where(r => MatchesSkillRule(r, normalizedSkillId, slug, skillPrefixes))
                .ToArray();

            CollectScreenKeysFromExpertise(scopedZettels, scopedRules, screenAppKeySet);

            expertise = new GiExportedExpertisePack(
                SourceTag: normalizedSkillId,
                ExportedAtUnixMs: fullPack.ExportedAtUnixMs,
                Zettels: scopedZettels,
                Rules: scopedRules);
        }
        else
        {
            expertise = new GiExportedExpertisePack(normalizedSkillId, _clock.GetUtcNow().ToUnixTimeMilliseconds(), [], []);
        }

        // Fail-closed: never allow pin-vault to be packaged as a screen app key.
        var forbiddenScreenKey = screenAppKeySet.FirstOrDefault(IsForbiddenScreenKey);
        if (forbiddenScreenKey is not null)
        {
            var failedScan = new SkillSafetyScanReport(
                Passed: false,
                Findings: [$"Forbidden screen key '{forbiddenScreenKey}' cannot be packaged into a portable skill."],
                InspectedBytes: 0L,
                BundleSha256: string.Empty);
            return new SkillPackResult(false, null, failedScan, Error: failedScan.Findings[0]);
        }

        var screenAppKeys = screenAppKeySet.Count > 0 ? screenAppKeySet.ToArray() : null;
        if (screenAppKeys is { Length: > 0 })
        {
            expertise = EnsureScreenCompoundingExpertise(expertise, normalizedSkillId, title, summary, screenAppKeys, scripts, features);
        }

        // 3. Export calibrated Venn heads scoped strictly to this skill + serialize FP32/FP16 weight blobs to CAS
        var headRefs = new List<CompiledHeadBlobRef>();
        var weightBlobs = new List<SkillWeightBlob>();
        var casStore = ResolveCas();

        if (Context.ClassOf("ai.decision-gate") is not null)
        {
            var gate = Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
            var allHeads = await gate.ReadHeadsAsync(ct).ConfigureAwait(true);
            var matchedHeads = allHeads
                .Where(h => MatchesSkillHead(h, normalizedSkillId, slug, skillPrefixes, scripts))
                .ToArray();

            foreach (var dto in matchedHeads)
            {
                var (headRef, blob, rawBytes) = SkillWeightSerializer.SerializeDto(dto, useFloat16: false);
                _ = await casStore.PutAsync(Id.Brain.Value, rawBytes, ct).ConfigureAwait(true);
                headRefs.Add(headRef);
                weightBlobs.Add(blob);
            }
        }

        // 4. Verify scripts + BDD .feature specs (fail-closed!)
        var (bddPassed, bddTotal, bddErrors, compiledPeBlobs) = await RunBddAndScriptVerificationAsync(scripts, features, ct).ConfigureAwait(true);
        if (bddErrors.Count > 0)
        {
            var failedScan = new SkillSafetyScanReport(
                Passed: false,
                Findings: [.. bddErrors],
                InspectedBytes: 0L,
                BundleSha256: string.Empty);
            return new SkillPackResult(false, null, failedScan, Error: string.Join("; ", bddErrors));
        }

        // 5. Build & sign EvalCertificate from TrainingGym scorecards / head calibration
        var (epoch, passAt1, baselinePassAt1, offloadRatio, ece, foilFalsePositives) = await ResolveEvalMetricsAsync(headRefs, ct).ConfigureAwait(true);
        var now = _clock.GetUtcNow();

        var manifest = new SkillManifest(
            SkillId: normalizedSkillId,
            Publisher: publisher,
            Version: cleanVersion,
            Title: title,
            Summary: summary,
            Icon: "sparkles",
            Category: "Skill",
            RequiredEntityContracts: requiredEntities,
            CompiledHeadCount: headRefs.Count,
            ZettelCount: expertise?.Zettels?.Length ?? 0,
            RuleCount: expertise?.Rules?.Length ?? 0,
            ScriptCount: scripts.Length,
            FeatureCount: features.Length,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: now,
            ScreenAppKeys: screenAppKeys);

        var unsignedCert = new EvalCertificate(
            BundleSha256: string.Empty,
            Epoch: epoch,
            HeldOutPassAt1: passAt1,
            BaselinePassAt1: baselinePassAt1,
            OffloadRatio: offloadRatio,
            ExpectedCalibrationError: ece,
            FoilFalsePositives: foilFalsePositives,
            BddPassedCount: bddPassed,
            BddTotalCount: bddTotal,
            IssuedAt: now,
            SignerPublicKey: string.Empty,
            SignatureBase64: string.Empty);

        var unsignedBundle = new SkillBundle(
            Manifest: manifest,
            CompiledHeads: [.. headRefs],
            WeightBlobs: [.. weightBlobs],
            Expertise: expertise,
            Scripts: scripts,
            FeatureFiles: features,
            EvalCertificate: unsignedCert,
            PublisherSignatureBase64: string.Empty,
            Sha256: string.Empty);

        var (privKey, pubKey) = SkillBundleSigning.DeriveDeterministicKeyPair(publisher);
        var signedBundle = SkillBundleSigning.SignBundle(unsignedBundle, privKey, pubKey);

        // 6. Privacy, PII/secret, PE metadata, [EntityContract], and 20 MiB scan (fail-closed!)
        var scanReport = BundlePrivacyAndSafetyScanner.Scan(
            signedBundle,
            compiledPeBlobs,
            requireSigned: true,
            requireFeatureFiles: true);
        if (!scanReport.Passed)
        {
            return new SkillPackResult(
                Succeeded: false,
                Bundle: null,
                SafetyScan: scanReport,
                CasHash: null,
                Error: string.Join("; ", scanReport.Findings));
        }

        // 7. Store .intochatskill bundle in CAS
        var bundleBytes = JsonSerializer.SerializeToUtf8Bytes(signedBundle, MarketplaceContractsJson.Default.SkillBundle);
        var casHash = await casStore.PutAsync(Id.Brain.Value, bundleBytes, ct).ConfigureAwait(true);

        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            var resolvedOut = Path.GetFullPath(outputPath.Trim());
            var parentDir = Path.GetDirectoryName(resolvedOut);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            await File.WriteAllBytesAsync(resolvedOut, bundleBytes, ct).ConfigureAwait(true);
        }

        return new SkillPackResult(
            Succeeded: true,
            Bundle: signedBundle,
            SafetyScan: scanReport,
            CasHash: casHash,
            Error: null);
    }

}
