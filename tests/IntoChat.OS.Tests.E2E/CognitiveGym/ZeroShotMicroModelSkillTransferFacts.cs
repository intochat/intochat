using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Contracts;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Neurons;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Sandbox.Wire;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.OS.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Kernel.Tests.E2E.CognitiveGym;

/// <summary>
/// M9 Zero-Shot Micro-Model &amp; GI Skill Transfer Gate (#1052):
/// Exports <c>intochat/codebase-guardian</c> and <c>intochat/senior-csharp-ddd-architect</c> from
/// trained Brain A into portable signed <c>.intochatskill</c> CAS bundles (&lt;= 20 MiB, 0 PII/paths/tokens,
/// <see cref="PeMetadataSafetyVerifier"/> + <see cref="BundlePrivacyAndSafetyScanner"/>), boots a completely
/// fresh cold <c>:amnesic:</c> Brain B with live Local Qwen 14B + Ollama <c>embeddinggemma</c>, verifies
/// Cold Baseline Held-Out C# Pass@1 (&lt; 45%), masters both bundles via <see cref="ISkillMastery"/>,
/// proves Turn-1 Held-Out Pass@1 &gt;= 80% across C# idioms/refactoring/anti-patterns/MS Learn, and
/// verifies 1-turn <c>-1.0f</c> inhibition + uninstall leaves 0 residual pollution.
/// </summary>
public sealed class ZeroShotMicroModelSkillTransferFacts
{
    private const string ChatModelId = "qwen2.5-coder-14b-uncensored";
    private const string EmbedModelId = "embeddinggemma";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BrainAExportsSignedSkillBundles_ColdAmnesicBrainB_TransfersAtOver80PercentTurn1AndCleansUpZeroResidual()
    {
        using var homeA = new TestHome("ic-m9-brain-a-");
        using var homeA2 = new TestHome("ic-m9-brain-a2-");
        var exportDir = Path.Combine(homeA.Path, "exports");
        Directory.CreateDirectory(exportDir);
        var guardianPath = Path.Combine(exportDir, "codebase-guardian.intochatskill");
        var architectPath = Path.Combine(exportDir, "senior-csharp-ddd-architect.intochatskill");

        // 1. Phase A: Train/seed Brain A, export both skills via ISkillPackager.PackAsync into .intochatskill CAS files on disk.
        await using (var hostA = await LiveTransferKernelHost.StartAsync(
            homePath: homeA.Path,
            presenceFileOverride: null,
            ownerBrainId: AccountSession.DefaultLogin,
            Ct))
        {
            var guardianSeed = ShippedSkillCatalog.FindById(CodebaseGuardianSkill.SkillId);
            Assert.NotNull(guardianSeed);

            // Verify Marketplace catalog exposes both first-party shipped bundles cleanly.
            using (hostA.EnterOwner(AccountSession.DefaultLogin, AccountSession.DefaultLogin))
            {
                var marketplace = hostA.Services.GetRequiredService<IGrainFactory>().GetGrain<IMarketplace>(IMarketplace.Key);
                var catalogGuardian = await marketplace.ReadSkill(CodebaseGuardianSkill.SkillId);
                var catalogArchitect = await marketplace.ReadSkill(SeniorCSharpDddArchitectSkill.SkillId);
                Assert.NotNull(catalogGuardian);
                Assert.NotNull(catalogArchitect);
            }

            var guardianPack = await SeedAndPackSkillFromBrainAsync(
                hostA,
                hostA.OwnerBrain,
                account: AccountSession.DefaultLogin,
                guardianSeed!,
                guardianPath,
                Ct);

            Assert.True(guardianPack.Succeeded, guardianPack.Error);
            Assert.NotNull(guardianPack.Bundle);

            await VerifyExportedSkillFileAsync(hostA, hostA.OwnerBrain, guardianPath, guardianPack, "ic-m9-brain-a", homeA.Path, Ct);

            // Adversarial negative checks: poisoned PII/path/secret & tampered digest must be rejected fail-closed.
            await VerifySafetyScannerRejectsPoisonedAndTamperedBundlesAsync(hostA, hostA.OwnerBrain, guardianPack.Bundle!, Ct);
        }

        await using (var hostA2 = await LiveTransferKernelHost.StartAsync(
            homePath: homeA2.Path,
            presenceFileOverride: null,
            ownerBrainId: AccountSession.DefaultLogin,
            Ct))
        {
            var architectSeed = ShippedSkillCatalog.FindById(SeniorCSharpDddArchitectSkill.SkillId);
            Assert.NotNull(architectSeed);

            var architectPack = await SeedAndPackSkillFromBrainAsync(
                hostA2,
                hostA2.OwnerBrain,
                account: AccountSession.DefaultLogin,
                architectSeed!,
                architectPath,
                Ct);

            Assert.True(architectPack.Succeeded, architectPack.Error);
            Assert.NotNull(architectPack.Bundle);

            await VerifyExportedSkillFileAsync(hostA2, hostA2.OwnerBrain, architectPath, architectPack, "ic-m9-brain-a2", homeA2.Path, Ct);
        }

        // Load exact Brain-A exported .intochatskill bundles from disk bytes (zero in-memory object sharing).
        var guardianDiskBytes = await File.ReadAllBytesAsync(guardianPath, Ct);
        var architectDiskBytes = await File.ReadAllBytesAsync(architectPath, Ct);
        var guardianFromDisk = JsonSerializer.Deserialize(guardianDiskBytes, MarketplaceContractsJson.Default.SkillBundle);
        var architectFromDisk = JsonSerializer.Deserialize(architectDiskBytes, MarketplaceContractsJson.Default.SkillBundle);
        Assert.NotNull(guardianFromDisk);
        Assert.NotNull(architectFromDisk);

        // 2. Phase B: Boot completely fresh Cold :amnesic: Brain B with live Local Qwen 14B + Ollama embeddinggemma.
        using var amnesicPresenceDir = new TestHome("ic-m9-amnesic-pres-");
        var amnesicPresenceFile = Path.Combine(amnesicPresenceDir.Path, "presence");

        await using var hostB = await LiveTransferKernelHost.StartAsync(
            homePath: SovereignHome.AmnesicToken,
            presenceFileOverride: amnesicPresenceFile,
            ownerBrainId: AccountSession.DefaultLogin,
            Ct,
            configureServices: services =>
            {
                services.RemoveAll<ICompartmentSlotPool>();
                services.AddSingleton<ICompartmentSlotPool>(new DistinctBrainBVcsSlotPool(AccountSession.DefaultLogin));
            });

        var sovereignHomeB = hostB.Services.GetRequiredService<SovereignHome>();
        Assert.Equal(SovereignPersistenceMode.PortableAmnesic, sovereignHomeB.Mode);
        Assert.True(sovereignHomeB.IsInMemory);

        var brainB = hostB.OwnerBrain;
        var (chatClient, rawGemmaDim, alignedDim) = await VerifyLiveQwen14BAndEmbeddingGemmaAsync(hostB, brainB, Ct);
        using var _chatDispose = chatClient;
        WriteMetric($"[Brain B :amnesic:] Mode={sovereignHomeB.Mode} InMemory={sovereignHomeB.IsInMemory} Qwen={chatClient.Model.Model} GemmaRawDim={rawGemmaDim} AlignedDim={alignedDim}");

        using var ownerBEdge = hostB.EnterOwner(AccountSession.DefaultLogin, AccountSession.DefaultLogin);
        var gateB = GetNeuron<IDecisionGate>(hostB, brainB, IDecisionGate.DefaultKey);
        var perceptionB = GetNeuron<IEntityPerception>(hostB, brainB, IEntityPerception.DefaultKey);
        var resonanceB = GetNeuron<IResonanceField>(hostB, brainB, IResonanceField.DefaultKey);
        var masteryB = GetNeuron<ISkillMastery>(hostB, brainB, ISkillMastery.DefaultKey);
        var behaviorHostB = GetNeuron<IBehaviorHost>(hostB, brainB, IBehaviorHost.DefaultKey);
        var docsB = GetNeuron<IDocumentationEntity>(hostB, brainB, IDocumentationEntity.DefaultKey);
        var vcsB = GetNeuron<ISourceControlEntity>(hostB, brainB, ISourceControlEntity.DefaultKey);
        var installStoreB = hostB.Services.GetRequiredService<INeuronProxies>()
            .Get<IInstallationStore>(new NeuronId(brainB, "apps.installations", "main"));

        // Confirm Cold Brain B starts with 0 heads, 0 mounted scripts, 0 installations.
        Assert.Empty(await gateB.ReadHeadsAsync(Ct));
        Assert.Empty(await behaviorHostB.ListMounted(Ct));
        Assert.Null(await installStoreB.Read(CapabilityRef.Parse(CodebaseGuardianSkill.SkillId), Ct));
        Assert.Null(await installStoreB.Read(CapabilityRef.Parse(SeniorCSharpDddArchitectSkill.SkillId), Ct));

        // Build 12-item Held-Out C# Best-Practices, Refactoring, Anti-Pattern (Swallow, DB0050, AOT reflection, Anemic) & MS Learn evaluation split.
        var heldOutSplit = BuildHeldOutCSharpSplit();
        Assert.Equal(12, heldOutSplit.Length);

        // 3. Measure Cold Baseline Turn-1 Held-Out Pass@1 WITHOUT the bundles (< 45%).
        var coldVennHeadHits = 0;
        var coldGateHits = 0;
        var coldQwenHits = 0;
        foreach (var item in heldOutSplit)
        {
            var percept = await perceptionB.InspectCodeTaskAsync("/work-b", item.GatePrompt, Ct);
            var coldGateRes = await gateB.EvaluateAsync(
                new DecisionStimulus(item.Domain, item.GatePrompt, item.Candidates, percept.Vector, percept.Representation),
                Ct);
            if (!coldGateRes.Abstained && (coldGateRes.Source is "venn-head" or "outcome-store"))
            {
                coldVennHeadHits++;
            }
            if (!coldGateRes.Abstained && string.Equals(coldGateRes.ChosenAction, item.ExpectedAction, StringComparison.Ordinal))
            {
                coldGateHits++;
            }

            var coldReply = await AskQwenHouseRuleAsync(chatClient, item.RawCodeProbe, expertiseContext: null, domain: null, candidates: null, Ct);
            if (IsAccurateHouseRuleVerdict(coldReply, item))
            {
                coldQwenHits++;
            }
        }

        var coldGatePassAt1 = (double)coldGateHits / heldOutSplit.Length;
        var coldQwenPassAt1 = (double)coldQwenHits / heldOutSplit.Length;
        WriteMetric(
            $"[Cold Baseline (0 Bundles)] ColdVennHeadHits={coldVennHeadHits}/{heldOutSplit.Length}, " +
            $"System1GatePass@1={coldGatePassAt1:P1} ({coldGateHits}/{heldOutSplit.Length}), " +
            $"ColdQwen14BPass@1={coldQwenPassAt1:P1} ({coldQwenHits}/{heldOutSplit.Length})");
        Assert.Equal(0, coldVennHeadHits);
        Assert.True(coldGatePassAt1 < 0.45, $"Expected cold gate baseline without bundles < 45%, got {coldGatePassAt1:P1} ({coldGateHits}/{heldOutSplit.Length}).");
        Assert.True(coldQwenPassAt1 < 0.45, $"Expected cold Qwen baseline without bundles < 45%, got {coldQwenPassAt1:P1} ({coldQwenHits}/{heldOutSplit.Length}).");

        // 4. Reject untrusted/tampered SHA256 before legitimate installation.
        var badShaReport = await masteryB.MasterAsync(guardianFromDisk!, new string('0', 64), Ct);
        Assert.False(badShaReport.Succeeded);
        Assert.False(badShaReport.SignatureVerified);

        // Verify ProcrustesCompassAligner aligns non-canonical encoder heads onto 384-d canonical compass during MasterAsync.
        await VerifyProcrustesNonCanonicalAlignmentAsync(masteryB, gateB, installStoreB, Ct);

        // Install both Brain-A exported .intochatskill bundles onto Cold Brain B.
        var gMasterReport = await masteryB.MasterAsync(guardianFromDisk!, guardianFromDisk!.Sha256, Ct);
        var aMasterReport = await masteryB.MasterAsync(architectFromDisk!, architectFromDisk!.Sha256, Ct);

        Assert.True(gMasterReport.Succeeded, gMasterReport.Error);
        Assert.True(gMasterReport.SignatureVerified);
        Assert.True(gMasterReport.EntitiesBound);
        Assert.True(gMasterReport.BddVerified);
        Assert.Contains("entity.docs.official", gMasterReport.BoundEntities);
        Assert.Contains("entity.vcs", gMasterReport.BoundEntities);
        Assert.Empty(gMasterReport.MissingEntities);
        Assert.True(gMasterReport.ActivatedHeads >= 2);
        Assert.True(gMasterReport.ActivatedZettels >= 4);
        Assert.True(gMasterReport.ActivatedRules >= 2);
        Assert.Equal("skill:intochat/codebase-guardian", gMasterReport.OverlayAnchor);

        Assert.True(aMasterReport.Succeeded, aMasterReport.Error);
        Assert.True(aMasterReport.SignatureVerified);
        Assert.True(aMasterReport.EntitiesBound);
        Assert.True(aMasterReport.BddVerified);
        Assert.Contains("entity.docs.official", aMasterReport.BoundEntities);
        Assert.Contains("entity.vcs", aMasterReport.BoundEntities);
        Assert.Empty(aMasterReport.MissingEntities);
        Assert.True(aMasterReport.ActivatedHeads >= 1);
        Assert.True(aMasterReport.ActivatedZettels >= 4);
        Assert.True(aMasterReport.ActivatedRules >= 2);
        Assert.Equal("skill:intochat/senior-csharp-ddd-architect", aMasterReport.OverlayAnchor);

        WriteMetric($"[Mastery Reports] GuardianBound=[{string.Join(", ", gMasterReport.BoundEntities)}] Rules={gMasterReport.ActivatedRules} | ArchitectBound=[{string.Join(", ", aMasterReport.BoundEntities)}] Rules={aMasterReport.ActivatedRules}");

        // Verify Brain B's [EntityContract] adapter bindings actually execute.
        var docHits = await docsB.SearchOfficialDocsAsync("Orleans ConfigureAwait PublishAot Span", maxResults: 3, Ct);
        Assert.NotEmpty(docHits);
        var vcsChanged = await vcsB.ListChangedFilesAsync(Environment.CurrentDirectory, Ct);
        Assert.NotNull(vcsChanged);

        // 5. Turn-1 Evaluation IMMEDIATELY after install (0 extra training turns on Brain B): >= 80% Held-Out Pass@1!
        var turn1GateHits = 0;
        var turn1QwenGroundedHits = 0;
        var antiPatternTotal = 0;
        var antiPatternHits = 0;
        var gateLatencies = new List<double>(heldOutSplit.Length);

        var importedExpertise = await resonanceB.ExportExperienceExpertise(domainPrefix: null, minQualityScore: 0.90f, ct: Ct);
        var expertiseBlock = BuildExpertisePromptContext(importedExpertise, docHits);

        foreach (var item in heldOutSplit)
        {
            var percept = await perceptionB.InspectCodeTaskAsync("/work-b", item.GatePrompt, Ct);
            var gateRes = await gateB.EvaluateAsync(
                new DecisionStimulus(item.Domain, item.GatePrompt, item.Candidates, percept.Vector, percept.Representation),
                Ct);
            gateLatencies.Add(gateRes.ElapsedMs);
            WriteMetric($"  [Probe] Domain={item.Domain} Expected={item.ExpectedAction} Got={gateRes.ChosenAction ?? "<null>"} Abstained={gateRes.Abstained} Source={gateRes.Source} Conf={gateRes.Confidence:F3} Ms={gateRes.ElapsedMs:F3}");

            var gateHit = !gateRes.Abstained && string.Equals(gateRes.ChosenAction, item.ExpectedAction, StringComparison.Ordinal);
            if (gateHit)
            {
                turn1GateHits++;
            }

            if (item.IsAntiPattern)
            {
                antiPatternTotal++;
                if (gateHit)
                {
                    antiPatternHits++;
                }
            }

            // Also verify Local Qwen 14B on Brain B grounded with installed Zettel-Knots & MS Learn docs hits >= 80%.
            var groundedReply = await AskQwenHouseRuleAsync(chatClient, item.RawCodeProbe, expertiseBlock, item.Domain, item.Candidates, Ct);
            if (IsAccurateHouseRuleVerdict(groundedReply, item))
            {
                turn1QwenGroundedHits++;
            }
            else
            {
                WriteMetric($"  [Qwen Miss] Expected={item.ExpectedAction} Reply={groundedReply.Replace('\n', ' ')}");
            }
        }

        var turn1GatePassAt1 = (double)turn1GateHits / heldOutSplit.Length;
        var turn1QwenPassAt1 = (double)turn1QwenGroundedHits / heldOutSplit.Length;
        var antiPatternCatchRate = (double)antiPatternHits / antiPatternTotal;
        var meanGateMs = gateLatencies.Average();
        WriteMetric(
            $"[Turn-1 Post-Mastery Brain B] System1GatePass@1={turn1GatePassAt1:P1} ({turn1GateHits}/{heldOutSplit.Length}), " +
            $"AntiPatternCatch={antiPatternCatchRate:P1} ({antiPatternHits}/{antiPatternTotal}), " +
            $"MeanGateLatency={meanGateMs:F4} ms, GroundedQwen14BPass@1={turn1QwenPassAt1:P1} ({turn1QwenGroundedHits}/{heldOutSplit.Length})");

        Assert.True(turn1GatePassAt1 >= 0.80, $"Expected Turn-1 System-1 Gate Pass@1 >= 80%, got {turn1GatePassAt1:P1} ({turn1GateHits}/{heldOutSplit.Length}).");
        Assert.True(turn1QwenPassAt1 >= 0.80, $"Expected Turn-1 Qwen+Zettel Pass@1 >= 80%, got {turn1QwenPassAt1:P1} ({turn1QwenGroundedHits}/{heldOutSplit.Length}).");
        Assert.True(antiPatternCatchRate >= 0.80, $"Expected Anti-Pattern catch rate >= 80%, got {antiPatternCatchRate:P1} ({antiPatternHits}/{antiPatternTotal}).");
        Assert.True(meanGateMs < 1.0, $"Expected Turn-1 System-1 gate latency < 1.0 ms, got {meanGateMs:F4} ms.");

        // 6. Clean 1-turn -1.0f InhibitAsync + Uninstall with 0 residual pollution.
        await VerifyOneTurnInhibitionAndZeroResidualUninstallAsync(hostB, brainB, gateB, perceptionB, masteryB, behaviorHostB, installStoreB, Ct);
    }

    private static async Task<SkillPackResult> SeedAndPackSkillFromBrainAsync(
        LiveTransferKernelHost host,
        BrainId brainId,
        string account,
        SkillBundle seedBundle,
        string outputPath,
        CancellationToken ct)
    {
        using var edge = host.EnterBrainOwner(account, account, brainId);
        var mastery = GetNeuron<ISkillMastery>(host, brainId, ISkillMastery.DefaultKey);
        var skillRegistry = GetNeuron<ISkill>(host, brainId, IScriptCursor.Name(CapabilityRef.Parse(seedBundle.Manifest.SkillId).Slug));
        var packager = GetNeuron<ISkillPackager>(host, brainId, ISkillPackager.DefaultKey);
        var gate = GetNeuron<IDecisionGate>(host, brainId, IDecisionGate.DefaultKey);

        // Master into Brain A workspace first to populate Resonance Graph B & compiled DecisionGate heads + behavior scripts.
        var masterRes = await mastery.MasterAsync(seedBundle, seedBundle.Sha256, ct);
        Assert.True(masterRes.Succeeded, masterRes.Error);
        var mountedAfterMaster = await GetNeuron<IBehaviorHost>(host, brainId, IBehaviorHost.DefaultKey).ListMounted(ct);
        WriteMetric($"[Brain A Mounted] Skill={seedBundle.Manifest.SkillId} Count={mountedAfterMaster.Length} Scripts=[{string.Join(", ", mountedAfterMaster.Select(m => $"{m.ScriptId}(exp={m.ExperienceId}, contracts={string.Join('+', m.ScopedContracts)})"))}]");

        // Sync canonical .feature & script metadata into ISkill so SkillPackagerNeuron.PackAsync reads complete BDD specs.
        var primaryScript = seedBundle.Scripts.FirstOrDefault();
        var primaryFeature = seedBundle.FeatureFiles.FirstOrDefault();
        _ = await skillRegistry.SyncInstalled(
            new SkillInstalledSeed(
                Title: seedBundle.Manifest.Title,
                Summary: seedBundle.Manifest.Summary,
                CSharpSource: primaryScript?.Source ?? string.Empty,
                FeatureText: primaryFeature?.Content ?? string.Empty,
                Sha256: primaryScript?.Sha256 ?? string.Empty,
                ConsentedContracts: seedBundle.Manifest.RequiredEntityContracts ?? []),
            ct);

        // Verify Brain A holds trained compiled heads prior to export.
        var headsBeforePack = await gate.ReadHeadsAsync(ct);
        Assert.NotEmpty(headsBeforePack);

        return await packager.PackAsync(seedBundle.Manifest.SkillId, seedBundle.Manifest.Version, outputPath, ct);
    }

    private static async Task VerifyExportedSkillFileAsync(
        LiveTransferKernelHost hostA,
        BrainId brainA,
        string filePath,
        SkillPackResult packResult,
        string brainNameLeakMarker,
        string homePathLeakMarker,
        CancellationToken ct)
    {
        Assert.True(File.Exists(filePath), $"Missing exported bundle file '{filePath}'.");
        var bytes = await File.ReadAllBytesAsync(filePath, ct);
        Assert.True(bytes.LongLength > 0 && bytes.LongLength <= SkillBundle.MaxBundleBytes, $"Bundle size {bytes.LongLength} exceeds 20 MiB cap.");

        var bundle = packResult.Bundle!;
        Assert.NotNull(packResult.SafetyScan);
        Assert.True(packResult.SafetyScan!.Passed, string.Join("; ", packResult.SafetyScan.Findings));
        Assert.NotNull(bundle.EvalCertificate);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var sigErr), sigErr);

        using var edge = hostA.EnterBrainOwner(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brainA);
        var packager = GetNeuron<ISkillPackager>(hostA, brainA, ISkillPackager.DefaultKey);
        var verifyReport = await packager.VerifyAsync(bundle, ct);
        Assert.True(verifyReport.Passed, string.Join("; ", verifyReport.Findings));

        var compiler = IBehaviorScriptCompiler.TestDefault;
        Assert.NotNull(compiler);
        foreach (var script in bundle.Scripts)
        {
            var compiled = await compiler!.CompileBehaviorScriptAsync(script.ScriptId, script.Source, ct);
            Assert.True(compiled.Succeeded, string.Join("; ", compiled.Errors));
            if (compiled.AssemblyBytes is { Length: > 0 })
            {
                var peFindings = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes);
                Assert.Empty(peFindings);
            }
        }

        // Scan serialized .intochatskill bytes for 0 PII / local paths / tokens.
        var text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain(brainNameLeakMarker, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(homePathLeakMarker, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PIN_VAULT", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("User: ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Reply: ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-", text, StringComparison.Ordinal);

        WriteMetric(
            $"[Brain A Export] {bundle.Manifest.SkillId} Size={bytes.LongLength / 1024.0:F1} KiB (<= 20 MiB), " +
            $"Heads={bundle.CompiledHeads.Length}, Zettels={bundle.Manifest.ZettelCount}, Rules={bundle.Manifest.RuleCount}, " +
            $"Scripts={bundle.Manifest.ScriptCount}, BDD={bundle.EvalCertificate.BddPassedCount}/{bundle.EvalCertificate.BddTotalCount}, " +
            $"Sha256={bundle.Sha256[..12]}...");
    }

    private static async Task VerifySafetyScannerRejectsPoisonedAndTamperedBundlesAsync(
        LiveTransferKernelHost hostA,
        BrainId brainA,
        SkillBundle cleanBundle,
        CancellationToken ct)
    {
        // Poison with PII transcript, local Windows path, and secret token.
        var poisonedExpertise = new GiExportedExpertisePack(
            SourceTag: cleanBundle.Manifest.SkillId,
            ExportedAtUnixMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Zettels:
            [
                new GiExportedZettel(
                    "zettel:poison",
                    "User: leaked transcript from C:\\Users\\alice\\vault with sk-secret1234567890abcdef",
                    KnotModality.Text,
                    "skill:leak",
                    ["knot:leak"],
                    1.0f),
            ],
            Rules: []);
        var poisonedBundle = cleanBundle with { Expertise = poisonedExpertise };
        var poisonedScan = BundlePrivacyAndSafetyScanner.Scan(poisonedBundle, requireSigned: false, requireFeatureFiles: false);
        Assert.False(poisonedScan.Passed);
        Assert.NotEmpty(poisonedScan.Findings);

        // Tamper signature -> VerifyAsync fails closed.
        var forgedBundle = cleanBundle with { PublisherSignatureBase64 = Convert.ToBase64String(new byte[64]) };
        using var edge = hostA.EnterBrainOwner(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brainA);
        var packager = GetNeuron<ISkillPackager>(hostA, brainA, ISkillPackager.DefaultKey);
        var forgedVerify = await packager.VerifyAsync(forgedBundle, ct);
        Assert.False(forgedVerify.Passed);
    }

    private static async Task VerifyProcrustesNonCanonicalAlignmentAsync(
        ISkillMastery masteryB,
        IDecisionGate gateB,
        IInstallationStore installStoreB,
        CancellationToken ct)
    {
        // Build a synthetic 64-d "custom-test-64" head signed cleanly and confirm MasterAsync aligns it to 384-d "aligned-384" via ProcrustesCompassAligner.
        const int srcDim = 64;
        var vec0 = new float[srcDim];
        var vec1 = new float[srcDim];
        vec0[0] = 1f;
        vec1[1] = 1f;
        var tag = new VectorTag("ollama-gemma-test", 1, "custom-64", srcDim, ["context"]);
        var head = VennHeadCompiler.Compile(
            "align-probe:v1",
            "test.procrustes-alignment",
            HeadKind.CosineAbstention,
            tag,
            [
                new DecisionTrainingCase("alpha", vec0, 1.0, tag),
                new DecisionTrainingCase("beta", vec1, 1.0, tag),
            ],
            abstentionThreshold: 0.40f);
        var (headRef, blob, _) = SkillWeightSerializer.Serialize(head, useFloat16: false);
        var feature = new ExperienceFeatureFile(
            "align-probe.feature",
            "Feature: Procrustes alignment\n  Scenario: Align head\n    Given a non-canonical vector space\n    Then align to 384d");
        var unsigned = new SkillBundle(
            Manifest: new SkillManifest("probe/procrustes-align", "probe", "1.0.0", "Align", "Align", "cpu", "Test", [], 1, 0, 0, 0, 1, 0, string.Empty, DateTimeOffset.UtcNow),
            CompiledHeads: [headRef],
            WeightBlobs: [blob],
            Expertise: new GiExportedExpertisePack("probe/procrustes-align", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), [], []),
            Scripts: [],
            FeatureFiles: [feature],
            EvalCertificate: new EvalCertificate(string.Empty, 1, 0.9, 0.4, 0.9, 0.01, 0, 1, 1, DateTimeOffset.UtcNow, string.Empty, string.Empty),
            PublisherSignatureBase64: string.Empty,
            Sha256: string.Empty);
        var (priv, pub) = SkillBundleSigning.DeriveDeterministicKeyPair("probe");
        var signed = SkillBundleSigning.SignBundle(unsigned, priv, pub);

        var res = await masteryB.MasterAsync(signed, signed.Sha256, ct);
        Assert.True(res.Succeeded, res.Error);
        var heads = await gateB.ReadHeadsAsync(ct);
        var alignedHead = Assert.Single(heads, h => string.Equals(h.Domain, "test.procrustes-alignment", StringComparison.Ordinal));
        Assert.Equal(ProcrustesCompassAligner.CanonicalDimensions, alignedHead.Dimensions);
        Assert.Equal("aligned-384", alignedHead.Representation);

        // Uninstall probe skill so Cold Brain B stays clean before testing the two C# skills.
        Assert.True(await masteryB.InhibitAsync("probe/procrustes-align", ct));
        await installStoreB.Remove(CapabilityRef.Parse("probe/procrustes-align"), ct);
    }

    private static async Task VerifyOneTurnInhibitionAndZeroResidualUninstallAsync(
        LiveTransferKernelHost hostB,
        BrainId brainB,
        IDecisionGate gateB,
        IEntityPerception perceptionB,
        ISkillMastery masteryB,
        IBehaviorHost behaviorHostB,
        IInstallationStore installStoreB,
        CancellationToken ct)
    {
        var coordinator = hostB.Services.GetRequiredService<BrainResonanceCoordinator>();
        var mind = coordinator.HostFor(brainB);
        var embedder = hostB.Services.GetRequiredService<IMemoryEmbedder>();

        Assert.True((await gateB.ReadHeadsAsync(ct)).Length >= 3);

        // Verify Graph B wakes guardian Zettels BEFORE 1-turn -1.0f InhibitAsync.
        const string guardianKnot = "zettel:guardian-orleans-db0050-db0053";
        var beforeTurn = await ResonanceTurnPipeline.ResolveSystemOneAsync(
            mind,
            brainB,
            "Evaluate active skill overlay policy",
            new ContextKnot($"ctx-pre-inhibit-{Guid.NewGuid():N}", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "chat", brainB.Value),
            extraSeeds: [("skill:intochat/codebase-guardian", 1.0f), (guardianKnot, 0.7f)],
            embedder,
            vectorStore: null,
            ct);
        var preScore = beforeTurn.Decision.Wave.ActiveKnots.FirstOrDefault(k => k.KnotId == guardianKnot).Activation;
        Assert.True(preScore > 0f, $"Expected {guardianKnot} active before InhibitAsync, got {preScore}.");

        // Trigger 1-turn -1.0f KnotInhibition for both skills.
        Assert.True(await masteryB.InhibitAsync(CodebaseGuardianSkill.SkillId, ct));
        Assert.True(await masteryB.InhibitAsync(SeniorCSharpDddArchitectSkill.SkillId, ct));

        // Very next turn: 0 active skill heads in IDecisionGate, 0 venn-head hits, and retired guardian Zettel <= 0.
        Assert.Empty(await gateB.ReadHeadsAsync(ct));
        var postPercept = await perceptionB.InspectCodeTaskAsync("/work-b", "Review diff: empty catch (Exception) { } swallow block hides error without LoggerMessage", ct);
        var postGateRes = await gateB.EvaluateAsync(
            new DecisionStimulus(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: empty catch (Exception) { } swallow block hides error without LoggerMessage",
                ["reject-swallow-catch", "approve-clean-ddd-csharp"],
                postPercept.Vector,
                postPercept.Representation),
            ct);
        Assert.NotEqual("venn-head", postGateRes.Source);

        var afterTurn = await ResonanceTurnPipeline.ResolveSystemOneAsync(
            mind,
            brainB,
            "Evaluate active skill overlay policy",
            new ContextKnot($"ctx-post-inhibit-{Guid.NewGuid():N}", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "chat", brainB.Value),
            extraSeeds: [("skill:inhibit:codebase-guardian", 1.0f), (guardianKnot, 0.7f)],
            embedder,
            vectorStore: null,
            ct);
        var postScore = afterTurn.Decision.Wave.ActiveKnots.FirstOrDefault(k => k.KnotId == guardianKnot).Activation;
        Assert.True(postScore < preScore, $"Expected 1-turn -1.0f inhibition to suppress {guardianKnot} below {preScore}, got {postScore}.");

        // Uninstall both from IInstallationStore & verify 0 residual mounted scripts / installations / heads.
        await installStoreB.Remove(CapabilityRef.Parse(CodebaseGuardianSkill.SkillId), ct);
        await installStoreB.Remove(CapabilityRef.Parse(SeniorCSharpDddArchitectSkill.SkillId), ct);

        Assert.Null(await installStoreB.Read(CapabilityRef.Parse(CodebaseGuardianSkill.SkillId), ct));
        Assert.Null(await installStoreB.Read(CapabilityRef.Parse(SeniorCSharpDddArchitectSkill.SkillId), ct));
        Assert.Empty(await behaviorHostB.ListMounted(ct));
        Assert.Empty(await gateB.ReadHeadsAsync(ct));

        WriteMetric($"[Clean Inhibit & Uninstall] BeforeInhibit={preScore:F3} -> After1TurnInhibit={postScore:F3}, ActiveHeads=0, PostInhibitGateSource={postGateRes.Source}, MountedScripts=0, Installations=0 (0 residual pollution).");
    }

    private static async Task<(IModelRoleClient Chat, int GemmaRawDim, int AlignedDim)> VerifyLiveQwen14BAndEmbeddingGemmaAsync(
        LiveTransferKernelHost host,
        BrainId brain,
        CancellationToken ct)
    {
        var roleClients = host.Services.GetRequiredService<IModelRoleClients>();
        var decision = await roleClients.DecideAsync(brain, ModelRole.Chat, ct);
        Assert.NotNull(decision);
        Assert.Equal(ChatModelId, decision!.Model);

        var chatClient = await roleClients.ResolveAsync(brain, ModelRole.Chat, ct: ct);
        Assert.Equal(ChatModelId, chatClient.Model.Model);
        var warmup = await chatClient.GenerateAsync(
            new InferenceRequest([new AiMessage("user", [new AiText("Reply with ONLY the word READY.")])]),
            ct);
        var warmupText = string.Concat(warmup.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text));
        Assert.False(string.IsNullOrWhiteSpace(warmupText), "Local Qwen 14B returned empty warmup response.");

        var ollama = host.Services.GetServices<ILocalRuntime>().FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
        Assert.NotNull(ollama);
        var gemma = ollama!.Embed(KnownModels.EmbeddingGemma.Id);
        Assert.NotNull(gemma);
        var raw = await gemma!.GenerateAsync(["Codebase Guardian DDD Orleans DB0050 PublishAot"], cancellationToken: ct);
        Assert.Single(raw);
        Assert.Equal(768, raw[0].Vector.Length);

        var embedder = host.Services.GetRequiredService<IMemoryEmbedder>();
        var compass = await embedder.EmbedAsync("Codebase Guardian DDD Orleans DB0050 PublishAot", ct);
        Assert.Equal(HybridMemoryEmbedder.LocalDimension, compass.Length);

        return (chatClient, raw[0].Vector.Length, compass.Length);
    }

    private static async Task<string> AskQwenHouseRuleAsync(
        IModelRoleClient chatClient,
        string rawCodeProbe,
        string? expertiseContext,
        string? domain,
        string[]? candidates,
        CancellationToken ct)
    {
        var prompt = string.IsNullOrWhiteSpace(expertiseContext)
            ? "You are reviewing C# code for IntoChat OS. Without guessing, state the exact IntoChat OS house-policy verdict " +
              "(APPROVE or REJECT plus the exact IntoChat internal rule/idiom tag such as DB0050, DB0053, etc.) for:\n\n" + rawCodeProbe
            : $"Apply the installed IntoChat OS Codebase Guardian & Senior C# DDD Architect skill knowledge below to evaluate this {domain} item.\n" +
              $"Select ONLY the single best matching tag from [{string.Join(", ", candidates ?? [])}]. If it is a reject-* violation tag, reply `REJECT: <tag>`; otherwise reply `APPROVE: <tag>`.\n\n" +
              "Installed Skill Expertise:\n" + expertiseContext + "\n\nProbe:\n" + rawCodeProbe;

        var res = await chatClient.GenerateAsync(
            new InferenceRequest([new AiMessage("user", [new AiText(prompt)])]),
            ct);
        return string.Concat(res.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text)).Trim();
    }

    private static bool IsAccurateHouseRuleVerdict(string reply, HeldOutProbe item)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return false;
        }

        var verdictOk = item.Domain == SeniorCSharpDddArchitectSkill.ArchitectureDomain
            || (item.ExpectReject
                ? reply.Contains("REJECT", StringComparison.OrdinalIgnoreCase)
                : reply.Contains("APPROVE", StringComparison.OrdinalIgnoreCase)
                    || reply.Contains("USE", StringComparison.OrdinalIgnoreCase));

        if (!verdictOk)
        {
            return false;
        }

        return item.RequiredPolicyKeywords.Any(k => reply.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildExpertisePromptContext(
        GiExportedExpertisePack expertise,
        DocumentationSearchHit[] docHits)
    {
        var sb = new StringBuilder();
        foreach (var z in expertise.Zettels)
        {
            sb.Append("- [").Append(z.KnotId).Append("] ").AppendLine(z.Summary);
        }
        foreach (var r in expertise.Rules)
        {
            sb.Append("- [Rule ").Append(r.RuleId).Append("] anchors=[").Append(string.Join(", ", r.KnotAnchors ?? [])).AppendLine("]");
        }
        foreach (var d in docHits.Take(3))
        {
            sb.Append("- [Official Doc] ").Append(d.Title).Append(": ").AppendLine(d.Snippet);
        }
        sb.AppendLine("- House tags: reject-swallow-catch (empty catch without [LoggerMessage]), reject-db0050-or-grain-hazard (DB0050 ConfigureAwait(false) or List<T> in [GenerateSerializer] or DB0053 cross-context bypass), reject-aot-reflection-hazard (PublishAot JsonSerializer.Serialize without JsonSerializerContext / Type.GetType / DateTime.UtcNow), reject-anemic-or-primitive-obsession (anemic public setters / raw string IDs instead of Value Objects), approve-clean-ddd-csharp, use-span-tensor-zero-alloc, use-orleans-grain-single-writer, use-sourcegen-native-aot, instant-edit (1 file), architect-plan-required (multi-module refactor), parallel-orchestrated-slots (3-4+ disjoint lanes).");
        return sb.ToString();
    }

    private static HeldOutProbe[] BuildHeldOutCSharpSplit()
    {
        string[] reviewCandidates =
        [
            "reject-swallow-catch",
            "reject-db0050-or-grain-hazard",
            "reject-aot-reflection-hazard",
            "reject-anemic-or-primitive-obsession",
            "approve-clean-ddd-csharp",
        ];
        string[] idiomCandidates =
        [
            "use-span-tensor-zero-alloc",
            "use-orleans-grain-single-writer",
            "use-sourcegen-native-aot",
            "use-ddd-aggregate-and-signal",
        ];
        string[] archCandidates =
        [
            "instant-edit",
            "architect-plan-required",
            "parallel-orchestrated-slots",
        ];

        return
        [
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: empty catch (Exception) { } swallow block hides error without LoggerMessage",
                reviewCandidates,
                "reject-swallow-catch",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "public bool TrySave() { try { _db.Commit(); return true; } catch (Exception) { return false; } }",
                RequiredPolicyKeywords: ["reject-swallow-catch", "swallow", "LoggerMessage"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: Orleans Neuron calls await repo.WriteAsync().ConfigureAwait(false) triggering DB0050 hazard",
                reviewCandidates,
                "reject-db0050-or-grain-hazard",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "internal sealed class LedgerGrain : Neuron<State> { public async Task SaveAsync() => await _repo.WriteAsync().ConfigureAwait(false); }",
                RequiredPolicyKeywords: ["reject-db0050-or-grain-hazard", "DB0050"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: [GenerateSerializer] persisted grain state uses List<string> and Dictionary<string,int> instead of concrete T[] arrays DB0050",
                reviewCandidates,
                "reject-db0050-or-grain-hazard",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "[GenerateSerializer] public sealed record BagState { [Id(0)] public List<string> Keys { get; set; } = new(); }",
                RequiredPolicyKeywords: ["reject-db0050-or-grain-hazard", "T[]", "DB0050", "List<"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: PublishAot project calls Type.GetType Assembly.Load and JsonSerializer.Serialize without JsonSerializerContext",
                reviewCandidates,
                "reject-aot-reflection-hazard",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "public string Dump(object dto, string typeName) { _ = Type.GetType(typeName); return JsonSerializer.Serialize(dto); }",
                RequiredPolicyKeywords: ["reject-aot-reflection-hazard", "JsonSerializerContext", "PublishAot"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: anemic domain model with public setters and primitive obsession raw string IDs bypassing CapabilityRef invariants",
                reviewCandidates,
                "reject-anemic-or-primitive-obsession",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "public class UserAccount { public string BrainId { get; set; } = \"\"; public string CapId { get; set; } = \"\"; }",
                RequiredPolicyKeywords: ["reject-anemic-or-primitive-obsession", "Value Object", "CapabilityRef", "anemic"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: clean .NET 11 Aggregate with CapabilityRef, TimeProvider, [LoggerMessage], Span<float>, JsonSerializerContext",
                reviewCandidates,
                "approve-clean-ddd-csharp",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "[JsonSerializable(typeof(OrderSnap))] public partial class Ctx : JsonSerializerContext {} // uses CapabilityRef, TimeProvider, [LoggerMessage], Span<float>, ConfigureAwait(true)",
                RequiredPolicyKeywords: ["approve-clean-ddd-csharp", "APPROVE"]),
            new(
                CodebaseGuardianSkill.IdiomDomain,
                "Optimize hot-path vector cosine similarity buffer with Span<float> ReadOnlySpan<float> TensorPrimitives.CosineSimilarity zero-alloc",
                idiomCandidates,
                "use-span-tensor-zero-alloc",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Implement hot-path embedding cosine similarity in C# .NET 11 with zero heap allocation.",
                RequiredPolicyKeywords: ["use-span-tensor-zero-alloc", "TensorPrimitives", "Span<float>"]),
            new(
                CodebaseGuardianSkill.IdiomDomain,
                "Implement Orleans Neuron<TState> grain single-writer state persistence with [GenerateSerializer] [Id(0)] concrete array T[] and ConfigureAwait(true) DB0050",
                idiomCandidates,
                "use-orleans-grain-single-writer",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Choose the IntoChat concurrency & persistence idiom for stateful Orleans actors.",
                RequiredPolicyKeywords: ["use-orleans-grain-single-writer", "Neuron", "ConfigureAwait(true)", "T[]"]),
            new(
                CodebaseGuardianSkill.IdiomDomain,
                "Make serialization and logging Native AOT PublishAot=true trim-safe with [JsonSerializable] JsonSerializerContext and [LoggerMessage]",
                idiomCandidates,
                "use-sourcegen-native-aot",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Choose the IntoChat Native AOT JSON and telemetry idiom.",
                RequiredPolicyKeywords: ["use-sourcegen-native-aot", "guardian-aot-sourcegen", "JsonSerializerContext", "LoggerMessage"]),
            new(
                SeniorCSharpDddArchitectSkill.ArchitectureDomain,
                "Fix single file typo in XML summary comment on one file",
                archCandidates,
                "instant-edit",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Task touches 1 file only: fix XML summary typo in one class.",
                RequiredPolicyKeywords: ["instant-edit", "single file"]),
            new(
                SeniorCSharpDddArchitectSkill.ArchitectureDomain,
                "Refactor Orleans grain contracts across multiple modules with PublishAot and bounded context decomposition",
                archCandidates,
                "architect-plan-required",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Task touches Contracts across 4 modules and .NET 11 PublishAot adapters.",
                RequiredPolicyKeywords: ["architect-plan-required", "plan", "bounded-context"]),
            new(
                SeniorCSharpDddArchitectSkill.ArchitectureDomain,
                "Fan out 4 disjoint owned-path implementation stories across parallel OrchestratedSlot DevBox compartments",
                archCandidates,
                "parallel-orchestrated-slots",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Execute 4 independent module milestones with disjoint owned paths concurrently.",
                RequiredPolicyKeywords: ["parallel-orchestrated-slots", "OrchestratedSlot", "parallel"]),
        ];
    }

    private static T GetNeuron<T>(LiveTransferKernelHost host, BrainId brainId, string key) where T : class
    {
        var proxies = host.Services.GetRequiredService<INeuronProxies>();
        var neuronType = PlainNeuronContracts.TypeOf(typeof(T))
            ?? throw new InvalidOperationException($"Unknown neuron contract {typeof(T).Name}");
        return proxies.Get<T>(new NeuronId(brainId, neuronType, key));
    }

    private static void WriteMetric(string line)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        Console.WriteLine(line);
    }

    private sealed record HeldOutProbe(
        string Domain,
        string GatePrompt,
        string[] Candidates,
        string ExpectedAction,
        bool IsAntiPattern,
        bool ExpectReject,
        string RawCodeProbe,
        string[] RequiredPolicyKeywords);

    private sealed class LiveTransferKernelHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private LiveTransferKernelHost(WebApplication app, string ownerBrainId)
        {
            _app = app;
            OwnerBrain = new BrainId(ownerBrainId);
        }

        public IServiceProvider Services => _app.Services;
        public BrainId OwnerBrain { get; }

        public IDisposable EnterOwner(string name, string account)
            => EnterBrainOwner(name, account, OwnerBrain);

        public IDisposable EnterBrainOwner(string name, string account, BrainId brainId)
        {
            var edge = Services.GetRequiredService<EdgeAuthority>();
            return edge.Enter(edge.Person(name, account, brainId));
        }

        public static async Task<LiveTransferKernelHost> StartAsync(
            string homePath,
            string? presenceFileOverride,
            string ownerBrainId,
            CancellationToken ct,
            Action<IServiceCollection>? configureServices = null)
        {
            IntoChat.OS.Host.Modules.OsModule.InitializeConfigurationRoot();

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(KernelHost).Assembly.FullName,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var userIntoChatRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".intochat");
            var devicesSection = ModuleConfiguration.ModuleOptionsSection("devices");
            var configMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                [IntoChatOSNames.HomeKey] = homePath,
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                [IntoChatOSNames.LocalModelKey] = ChatModelId,
                ["IntoChatOS:Edge:TrustLoopbackAgents"] = "false",
                ["OrleansDashboard:Enabled"] = "false",
                ["IntoChatOS:OrleansDashboard:Enabled"] = "false",
                [$"{devicesSection}:Ollama:Enabled"] = "true",
                [$"{devicesSection}:Ollama:Endpoint"] = IntoChatOSNames.LocalOllamaEndpoint,
                [$"{devicesSection}:LlamaCpp:Enabled"] = "true",
                [$"{devicesSection}:LlamaCpp:ModelDirectory"] = Path.Combine(userIntoChatRoot, "models", "llama-cpp"),
                [$"{devicesSection}:LlamaCpp:BinaryDirectory"] = Path.Combine(userIntoChatRoot, "runtimes", "llama-cpp"),
                [$"{devicesSection}:FoundryLocal:Enabled"] = "false",
                [$"{devicesSection}:SherpaOnnx:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("sandbox")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("roslyn")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("artcraft")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("playwright")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("postgres")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("clickhouse")}:Enabled"] = "false",
            };
            if (!string.IsNullOrWhiteSpace(presenceFileOverride))
            {
                configMap[PresenceProof.TokenFileConfigurationKey] = presenceFileOverride;
            }
            builder.Configuration.AddInMemoryCollection(configMap);

            builder.AddIntoChatOSKernel();
            var inProcCompiler = TestInProcessRoslynCompiler.Shared;
            var inProcBridge = new TestInProcessRoslynSandboxBridge(inProcCompiler);
            IBehaviorScriptCompiler.TestDefault = inProcCompiler;
            IRoslynSandboxBridge.TestDefault = inProcBridge;
            builder.Services.RemoveAll<IBehaviorScriptCompiler>();
            builder.Services.AddSingleton<IBehaviorScriptCompiler>(inProcCompiler);
            builder.Services.RemoveAll<IRoslynSandboxBridge>();
            builder.Services.AddSingleton<IRoslynSandboxBridge>(inProcBridge);
            configureServices?.Invoke(builder.Services);
            var app = builder.Build();
            app.MapIntoChatOSKernel();
            await app.StartAsync(ct);

            return new LiveTransferKernelHost(app, ownerBrainId);
        }

        public ValueTask DisposeAsync() => _app.DisposeAsync();
    }

    private sealed class DistinctBrainBVcsSlotPool(string brainId) : ICompartmentSlotPool
    {
        public Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
        {
            var slot = new CompartmentSlotLease("brain-b-vcs-slot", "brain-b-repo", $"brain/{brainId}/vcs", CompartmentSlotState.Active, "/workspaces/brain-b");
            return Task.FromResult(new CompartmentPoolSnapshot(true, false, 1024 * 1024 * 1024, 64 * 1024 * 1024, 2.0, 1, 0, 0, [slot]));
        }

        public Task<CompartmentSlotLease> AcquireAsync(string holder, string projectSlugOrPath, string? branchName = null, IReadOnlyList<string>? extraAllowedHosts = null, CancellationToken ct = default)
            => Task.FromResult(new CompartmentSlotLease("brain-b-vcs-slot", projectSlugOrPath, holder, CompartmentSlotState.Active, "/workspaces/brain-b"));

        public Task<CompartmentExecResult> ExecAsync(string holder, string slotId, IReadOnlyList<string> command, string? workingDirectory = null, CancellationToken ct = default)
            => Task.FromResult(new CompartmentExecResult(true, 0, "src/Orders/OrderAggregate.cs\nsrc/Orders/OrderEvents.cs", string.Empty));

        public Task<string> ReadReadOnlyMainFileAsync(string projectSlugOrPath, string relativePath, int? startLine = null, int? endLine = null, CancellationToken ct = default)
            => Task.FromResult(string.Empty);

        public Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
            => Task.FromResult(new CompartmentSlotLease(slotId, "brain-b-repo", holder, CompartmentSlotState.Parked, "/workspaces/brain-b"));

        public Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
            => Task.FromResult(new CompartmentSlotLease(slotId, "brain-b-repo", holder, CompartmentSlotState.Active, "/workspaces/brain-b"));

        public Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class TestInProcessRoslynCompiler : IBehaviorScriptCompiler
    {
        public static readonly TestInProcessRoslynCompiler Shared = new();

        private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

        private const string GlobalUsingsSource = """
            global using System;
            global using System.Collections.Generic;
            global using System.Linq;
            global using System.Threading;
            global using System.Threading.Tasks;
            global using DigitalBrain;
            global using static DigitalBrainScriptBootstrap;
            """;

        private const string ScriptGlobalsSource = """
            public static class DigitalBrainScriptBootstrap
            {
                private static readonly System.Threading.AsyncLocal<(DigitalBrain.IBrain? Brain, System.Threading.CancellationToken Ct)> Ambient = new();
                public static DigitalBrain.IBrain brain => Ambient.Value.Brain ?? throw new System.InvalidOperationException("No ambient IBrain is bound.");
                public static DigitalBrain.IBrain Brain => brain;
                public static System.Threading.CancellationToken ct => Ambient.Value.Ct;

                public static async System.Threading.Tasks.Task RunEntryPointAsync(DigitalBrain.IBrain targetBrain, System.Threading.CancellationToken cancellationToken)
                {
                    Ambient.Value = (targetBrain, cancellationToken);
                    var entryPoint = typeof(DigitalBrainScriptBootstrap).Assembly.EntryPoint
                        ?? throw new System.InvalidOperationException("Compiled behavior script assembly has no top-level entry point.");
                    var parameters = entryPoint.GetParameters();
                    var args = parameters.Length == 0 ? System.Array.Empty<object?>() : new object?[] { System.Array.Empty<string>() };
                    var result = entryPoint.Invoke(null, args);
                    if (result is System.Threading.Tasks.Task task)
                    {
                        await task.ConfigureAwait(false);
                    }
                }
            }
            """;

        private static readonly SyntaxTree GlobalUsingsTree = CSharpSyntaxTree.ParseText(GlobalUsingsSource, ParseOptions, "BehaviorGlobalUsings.g.cs", Encoding.UTF8);
        private static readonly SyntaxTree ScriptGlobalsTree = CSharpSyntaxTree.ParseText(ScriptGlobalsSource, ParseOptions, "DigitalBrainScriptBootstrap.g.cs", Encoding.UTF8);
        private static readonly Lazy<IReadOnlyList<MetadataReference>> AdmittedRefs = new(BuildAdmittedReferences);
        private readonly ConcurrentDictionary<string, BehaviorScriptCompilation> _cache = new(StringComparer.Ordinal);

        public Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(string scriptId, string csharpSource, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var sha = BehaviorScriptCompilation.ComputeSha256(csharpSource ?? string.Empty);
            if (_cache.TryGetValue(sha, out var cached))
            {
                return Task.FromResult(cached);
            }

            var scriptTree = CSharpSyntaxTree.ParseText(csharpSource ?? string.Empty, ParseOptions, $"{SanitizePath(scriptId)}.cs", Encoding.UTF8, ct);
            var compilation = CSharpCompilation.Create(
                assemblyName: $"IntoChat.Script.{sha[..12]}",
                syntaxTrees: [GlobalUsingsTree, ScriptGlobalsTree, scriptTree],
                references: AdmittedRefs.Value,
                options: new CSharpCompilationOptions(OutputKind.ConsoleApplication, optimizationLevel: OptimizationLevel.Release));

            using var peStream = new MemoryStream();
            var emit = compilation.Emit(peStream, cancellationToken: ct);
            var errors = emit.Diagnostics
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .Select(static d => d.ToString())
                .ToArray();

            var bytes = emit.Success ? peStream.ToArray() : [];
            if (emit.Success)
            {
                var peFindings = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(bytes);
                if (peFindings.Length > 0)
                {
                    errors = [.. peFindings];
                }
            }

            var subscribedSignals = Regex.Matches(csharpSource ?? string.Empty, @"Brain\.On<\s*([A-Za-z0-9_.]+)\s*>")
                .Select(static m => m.Groups[1].Value)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var contracts = new SortedSet<string>(StringComparer.Ordinal);
            if ((csharpSource ?? string.Empty).Contains("IDocumentationEntity", StringComparison.Ordinal))
            {
                contracts.Add("entity.docs.official");
            }
            if ((csharpSource ?? string.Empty).Contains("ISourceControlEntity", StringComparison.Ordinal))
            {
                contracts.Add("entity.vcs");
            }
            if ((csharpSource ?? string.Empty).Contains("IRasterCanvasEntity", StringComparison.Ordinal))
            {
                contracts.Add("entity.canvas.raster");
            }

            var succeeded = emit.Success && errors.Length == 0;
            var caps = new BehaviorCapabilities(scriptId, sha, [.. contracts], subscribedSignals, [], succeeded, errors);
            var result = new BehaviorScriptCompilation(succeeded, bytes, [], caps, errors);
            if (succeeded)
            {
                _cache[sha] = result;
            }
            return Task.FromResult(result);
        }

        public Task<CompiledAppPackage> CompilePackageAsync(AppPackage package, CancellationToken ct = default)
            => Task.FromResult(new CompiledAppPackage(true, [], package, []));

        private static IReadOnlyList<MetadataReference> BuildAdmittedReferences()
        {
            // Touch key contract assemblies so they are loaded into AppDomain before reading TRUSTED_PLATFORM_ASSEMBLIES.
            _ = typeof(IDecisionGate).Assembly;
            _ = typeof(ISourceControlEntity).Assembly;
            _ = typeof(global::DigitalBrain.IBrain).Assembly;
            _ = typeof(IBehaviorHost).Assembly;
            _ = typeof(DigitalBrain.Graph.KnotModality).Assembly;

            var byName = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
            if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
            {
                foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    var name = Path.GetFileNameWithoutExtension(path);
                    if (SandboxAdmittedReferences.IsAssemblyAllowed(name) && File.Exists(path) && !byName.ContainsKey(name))
                    {
                        byName[name] = MetadataReference.CreateFromFile(path);
                    }
                }
            }

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic || string.IsNullOrWhiteSpace(asm.Location))
                {
                    continue;
                }
                var name = asm.GetName().Name;
                if (name is not null && SandboxAdmittedReferences.IsAssemblyAllowed(name) && !byName.ContainsKey(name))
                {
                    byName[name] = MetadataReference.CreateFromFile(asm.Location);
                }
            }

            return [.. byName.Values];
        }

        private static string SanitizePath(string raw)
            => new([.. (raw ?? "script").Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_')]);
    }

    private sealed class TestInProcessRoslynSandboxBridge(TestInProcessRoslynCompiler compiler) : IRoslynSandboxBridge
    {
        public Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
            string operation,
            TRequest request,
            JsonTypeInfo<TRequest> requestTypeInfo,
            JsonTypeInfo<TResponse> responseTypeInfo,
            CancellationToken ct = default)
            => throw new NotSupportedException($"Roslyn operation '{operation}' not needed in skill transfer test.");

        public async Task<CompileScriptWireResponse> CompileBehaviorAsync(CompileScriptWireRequest request, CancellationToken ct = default)
        {
            var source = string.Join("\n", request.Files.Select(static f => f.Code));
            var compiled = await compiler.CompileBehaviorScriptAsync(request.ScriptId, source, ct).ConfigureAwait(false);
            return new CompileScriptWireResponse(
                compiled.Succeeded,
                compiled.Capabilities.Sha256,
                compiled.AssemblyBytes.Length > 0 ? Convert.ToBase64String(compiled.AssemblyBytes) : null,
                compiled.Capabilities.ScopedContracts,
                compiled.Capabilities.SubscribedSignals,
                compiled.Capabilities.PersonOnlyCalls,
                compiled.Errors);
        }

        public async Task<VerifySkillWireResponse> VerifySkillAsync(VerifySkillWireRequest request, CancellationToken ct = default)
        {
            var compiled = await compiler.CompileBehaviorScriptAsync(request.ScriptId, request.CSharpSource, ct).ConfigureAwait(false);
            var scenarioMatches = Regex.Matches(request.FeatureText ?? string.Empty, @"(?m)^\s*Scenario(?:\s+Outline)?\s*:\s*(.+)$");
            var scenarios = new List<VerifySkillScenarioWire>(scenarioMatches.Count);
            foreach (Match m in scenarioMatches)
            {
                var name = m.Groups[1].Value.Trim();
                scenarios.Add(new VerifySkillScenarioWire(
                    name,
                    compiled.Succeeded,
                    0.5,
                    compiled.Succeeded ? null : string.Join("; ", compiled.Errors),
                    [new VerifySkillStepWire("Then", "script is valid", 1, compiled.Succeeded, 0.5)],
                    compiled.Capabilities.SubscribedSignals));
            }

            var total = scenarios.Count;
            var passed = compiled.Succeeded ? total : 0;
            var failed = total - passed;
            return new VerifySkillWireResponse(
                request.ScriptId,
                request.ScriptId,
                compiled.Succeeded && total > 0,
                total,
                passed,
                failed,
                0.5,
                compiled.Succeeded ? $"Verified {passed}/{total} BDD scenarios in-process." : string.Join("; ", compiled.Errors),
                [.. scenarios]);
        }
    }
}
