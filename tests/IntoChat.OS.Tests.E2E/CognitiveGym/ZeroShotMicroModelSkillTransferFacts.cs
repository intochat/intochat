using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.OS.Tests.E2E.Support;
using IntoChat.OS.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Kernel.Tests.E2E.CognitiveGym;

/// <summary>
/// M9 Zero-Shot Micro-Model &amp; GI Skill Transfer Gate (#1052):
/// Exports <c>intochat/codebase-guardian</c> and <c>intochat/senior-csharp-ddd-architect</c> from
/// trained Brain A into portable signed <c>.intochatskill</c> CAS bundles (&lt;= 20 MiB, 0 PII/paths/tokens),
/// boots a fresh cold <c>:amnesic:</c> Brain B with live Local Qwen 14B + Ollama <c>embeddinggemma</c>,
/// verifies Cold Baseline Held-Out C# Pass@1 (&lt; 45%), masters both bundles via <see cref="ISkillMastery"/>,
/// proves Turn-1 Held-Out Pass@1 &gt;= 80%, and verifies 1-turn <c>-1.0f</c> inhibition + uninstall leaves 0 residual.
/// </summary>
public sealed class ZeroShotMicroModelSkillTransferFacts
{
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

        // 1. Phase A: Train/seed Brain A and export both skills into .intochatskill CAS files on disk.
        await using (var hostA = await SovereignKernelTestHost.StartAsync(homeA.Path, useInProcessRoslyn: true, ct: Ct))
        {
            var guardianSeed = ShippedSkillCatalog.FindById(CodebaseGuardianSkill.SkillId);
            Assert.NotNull(guardianSeed);

            using (hostA.EnterOwner())
            {
                var marketplace = hostA.Services.GetRequiredService<IGrainFactory>().GetGrain<IMarketplace>(IMarketplace.Key);
                Assert.NotNull(await marketplace.ReadSkill(CodebaseGuardianSkill.SkillId));
                Assert.NotNull(await marketplace.ReadSkill(SeniorCSharpDddArchitectSkill.SkillId));
            }

            var guardianPack = await SkillTransferVerificationSupport.SeedAndPackSkillFromBrainAsync(hostA, hostA.OwnerBrain, AccountSession.DefaultLogin, guardianSeed!, guardianPath, Ct);
            Assert.True(guardianPack.Succeeded && guardianPack.Bundle is not null, guardianPack.Error);

            await SkillTransferVerificationSupport.VerifyExportedSkillFileAsync(hostA, hostA.OwnerBrain, guardianPath, guardianPack, "ic-m9-brain-a", homeA.Path, Ct);
            await SkillTransferVerificationSupport.VerifySafetyScannerRejectsPoisonedAndTamperedBundlesAsync(hostA, hostA.OwnerBrain, guardianPack.Bundle!, Ct);
        }

        await using (var hostA2 = await SovereignKernelTestHost.StartAsync(homeA2.Path, useInProcessRoslyn: true, ct: Ct))
        {
            var architectSeed = ShippedSkillCatalog.FindById(SeniorCSharpDddArchitectSkill.SkillId);
            Assert.NotNull(architectSeed);

            var architectPack = await SkillTransferVerificationSupport.SeedAndPackSkillFromBrainAsync(hostA2, hostA2.OwnerBrain, AccountSession.DefaultLogin, architectSeed!, architectPath, Ct);
            Assert.True(architectPack.Succeeded && architectPack.Bundle is not null, architectPack.Error);

            await SkillTransferVerificationSupport.VerifyExportedSkillFileAsync(hostA2, hostA2.OwnerBrain, architectPath, architectPack, "ic-m9-brain-a2", homeA2.Path, Ct);
        }

        var guardianFromDisk = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(guardianPath, Ct), MarketplaceContractsJson.Default.SkillBundle);
        var architectFromDisk = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(architectPath, Ct), MarketplaceContractsJson.Default.SkillBundle);
        Assert.True(guardianFromDisk is not null && architectFromDisk is not null);

        // 2. Phase B: Boot completely fresh Cold :amnesic: Brain B with live Local Qwen 14B + Ollama embeddinggemma.
        using var amnesicPresenceDir = new TestHome("ic-m9-amnesic-pres-");
        var vcsSlot = new CompartmentSlotLease("brain-b-vcs-slot", "brain-b-repo", $"brain/{AccountSession.DefaultLogin}/vcs", CompartmentSlotState.Active, "/workspaces/brain-b");
        await using var hostB = await SovereignKernelTestHost.StartAsync(
            homePath: SovereignHome.AmnesicToken,
            presenceFileOverride: Path.Combine(amnesicPresenceDir.Path, "presence"),
            useInProcessRoslyn: true,
            configureServices: services =>
            {
                services.RemoveAll<ICompartmentSlotPool>();
                services.AddSingleton<ICompartmentSlotPool>(new DeterministicSlotPool(
                    slotCount: 1,
                    workspacePath: "/workspaces/brain-b",
                    defaultProjectKey: "brain-b-repo",
                    fixedExecStdout: "src/Orders/OrderAggregate.cs\nsrc/Orders/OrderEvents.cs",
                    initialSlots: [vcsSlot]));
            },
            ct: Ct);

        var sovereignHomeB = hostB.Services.GetRequiredService<SovereignHome>();
        Assert.Equal(SovereignPersistenceMode.PortableAmnesic, sovereignHomeB.Mode);
        Assert.True(sovereignHomeB.IsInMemory);

        var brainB = hostB.OwnerBrain;
        var (chatClient, rawGemmaDim, alignedDim) = await hostB.VerifyLiveQwen14BAndEmbeddingGemmaAsync(brainB, Ct);
        using var _chatDispose = chatClient;
        SovereignKernelTestHost.WriteMetric($"[Brain B :amnesic:] Mode={sovereignHomeB.Mode} InMemory={sovereignHomeB.IsInMemory} Qwen={chatClient.Model.Model} GemmaRawDim={rawGemmaDim} AlignedDim={alignedDim}");

        using var ownerBEdge = hostB.EnterOwner();
        var gateB = hostB.GetNeuron<IDecisionGate>(brainB, IDecisionGate.DefaultKey);
        var perceptionB = hostB.GetNeuron<IEntityPerception>(brainB, IEntityPerception.DefaultKey);
        var resonanceB = hostB.GetNeuron<IResonanceField>(brainB, IResonanceField.DefaultKey);
        var masteryB = hostB.GetNeuron<ISkillMastery>(brainB, ISkillMastery.DefaultKey);
        var behaviorHostB = hostB.GetNeuron<IBehaviorHost>(brainB, IBehaviorHost.DefaultKey);
        var docsB = hostB.GetNeuron<IDocumentationEntity>(brainB, IDocumentationEntity.DefaultKey);
        var vcsB = hostB.GetNeuron<ISourceControlEntity>(brainB, ISourceControlEntity.DefaultKey);
        var installStoreB = hostB.Services.GetRequiredService<INeuronProxies>().Get<IInstallationStore>(new NeuronId(brainB, "apps.installations", "main"));

        Assert.Empty(await gateB.ReadHeadsAsync(Ct));
        Assert.Empty(await behaviorHostB.ListMounted(Ct));
        Assert.Null(await installStoreB.Read(CapabilityRef.Parse(CodebaseGuardianSkill.SkillId), Ct));
        Assert.Null(await installStoreB.Read(CapabilityRef.Parse(SeniorCSharpDddArchitectSkill.SkillId), Ct));

        var heldOutSplit = SkillTransferVerificationSupport.BuildHeldOutCSharpSplit();
        Assert.Equal(12, heldOutSplit.Length);

        // 3. Cold Baseline Turn-1 Held-Out Pass@1 WITHOUT the bundles (< 45%).
        var (coldVennHeadHits, coldGateHits, coldQwenHits) = (0, 0, 0);
        foreach (var item in heldOutSplit)
        {
            var percept = await perceptionB.InspectCodeTaskAsync("/work-b", item.GatePrompt, Ct);
            var coldGateRes = await gateB.EvaluateAsync(new DecisionStimulus(item.Domain, item.GatePrompt, item.Candidates, percept.Vector, percept.Representation), Ct);
            if (!coldGateRes.Abstained && (coldGateRes.Source is "venn-head" or "outcome-store")) { coldVennHeadHits++; }
            if (!coldGateRes.Abstained && string.Equals(coldGateRes.ChosenAction, item.ExpectedAction, StringComparison.Ordinal)) { coldGateHits++; }
            if (SkillTransferVerificationSupport.IsAccurateHouseRuleVerdict(await SkillTransferVerificationSupport.AskQwenHouseRuleAsync(chatClient, item.RawCodeProbe, null, null, null, Ct), item)) { coldQwenHits++; }
        }

        Assert.Equal(0, coldVennHeadHits);
        Assert.True((double)coldGateHits / heldOutSplit.Length < 0.45, $"Expected cold gate baseline < 45%, got {coldGateHits}/{heldOutSplit.Length}.");
        Assert.True((double)coldQwenHits / heldOutSplit.Length < 0.45, $"Expected cold Qwen baseline < 45%, got {coldQwenHits}/{heldOutSplit.Length}.");

        // 4. Reject tampered SHA256, verify Procrustes alignment, and master both bundles onto Cold Brain B.
        var badShaReport = await masteryB.MasterAsync(guardianFromDisk!, new string('0', 64), Ct);
        Assert.False(badShaReport.Succeeded || badShaReport.SignatureVerified);
        await SkillTransferVerificationSupport.VerifyProcrustesNonCanonicalAlignmentAsync(masteryB, gateB, installStoreB, Ct);

        var gMasterReport = await masteryB.MasterAsync(guardianFromDisk!, guardianFromDisk!.Sha256, Ct);
        var aMasterReport = await masteryB.MasterAsync(architectFromDisk!, architectFromDisk!.Sha256, Ct);
        Assert.True(gMasterReport.Succeeded && gMasterReport.SignatureVerified && gMasterReport.EntitiesBound && gMasterReport.BddVerified, gMasterReport.Error);
        Assert.True(gMasterReport.BoundEntities.Contains("entity.docs.official") && gMasterReport.BoundEntities.Contains("entity.vcs") && gMasterReport.MissingEntities.Length == 0);
        Assert.True(gMasterReport.ActivatedHeads >= 2 && gMasterReport.ActivatedZettels >= 4 && gMasterReport.ActivatedRules >= 2);
        Assert.Equal("skill:intochat/codebase-guardian", gMasterReport.OverlayAnchor);

        Assert.True(aMasterReport.Succeeded && aMasterReport.SignatureVerified && aMasterReport.EntitiesBound && aMasterReport.BddVerified, aMasterReport.Error);
        Assert.True(aMasterReport.BoundEntities.Contains("entity.docs.official") && aMasterReport.BoundEntities.Contains("entity.vcs") && aMasterReport.MissingEntities.Length == 0);
        Assert.True(aMasterReport.ActivatedHeads >= 1 && aMasterReport.ActivatedZettels >= 4 && aMasterReport.ActivatedRules >= 2);
        Assert.Equal("skill:intochat/senior-csharp-ddd-architect", aMasterReport.OverlayAnchor);

        var docHits = await docsB.SearchOfficialDocsAsync("Orleans ConfigureAwait PublishAot Span", maxResults: 3, Ct);
        Assert.NotEmpty(docHits);
        Assert.NotNull(await vcsB.ListChangedFilesAsync(Environment.CurrentDirectory, Ct));

        // 5. Turn-1 Evaluation IMMEDIATELY after install (>= 80% Held-Out Pass@1).
        var (turn1GateHits, turn1QwenGroundedHits, antiPatternTotal, antiPatternHits) = (0, 0, 0, 0);
        var gateLatencies = new List<double>(heldOutSplit.Length);
        var expertiseBlock = SkillTransferVerificationSupport.BuildExpertisePromptContext(await resonanceB.ExportExperienceExpertise(domainPrefix: null, minQualityScore: 0.90f, ct: Ct), docHits);

        foreach (var item in heldOutSplit)
        {
            var percept = await perceptionB.InspectCodeTaskAsync("/work-b", item.GatePrompt, Ct);
            var gateRes = await gateB.EvaluateAsync(new DecisionStimulus(item.Domain, item.GatePrompt, item.Candidates, percept.Vector, percept.Representation), Ct);
            gateLatencies.Add(gateRes.ElapsedMs);
            var gateHit = !gateRes.Abstained && string.Equals(gateRes.ChosenAction, item.ExpectedAction, StringComparison.Ordinal);
            if (gateHit) { turn1GateHits++; }
            if (item.IsAntiPattern) { antiPatternTotal++; if (gateHit) { antiPatternHits++; } }
            if (SkillTransferVerificationSupport.IsAccurateHouseRuleVerdict(await SkillTransferVerificationSupport.AskQwenHouseRuleAsync(chatClient, item.RawCodeProbe, expertiseBlock, item.Domain, item.Candidates, Ct), item)) { turn1QwenGroundedHits++; }
        }

        Assert.True((double)turn1GateHits / heldOutSplit.Length >= 0.80, $"Expected Turn-1 System-1 Gate Pass@1 >= 80%, got {turn1GateHits}/{heldOutSplit.Length}.");
        Assert.True((double)turn1QwenGroundedHits / heldOutSplit.Length >= 0.80, $"Expected Turn-1 Qwen+Zettel Pass@1 >= 80%, got {turn1QwenGroundedHits}/{heldOutSplit.Length}.");
        Assert.True((double)antiPatternHits / antiPatternTotal >= 0.80, $"Expected Anti-Pattern catch rate >= 80%, got {antiPatternHits}/{antiPatternTotal}.");
        Assert.True(gateLatencies.Average() < 1.0, $"Expected Turn-1 System-1 gate latency < 1.0 ms, got {gateLatencies.Average():F4} ms.");

        // 6. Clean 1-turn -1.0f InhibitAsync + Uninstall with 0 residual pollution.
        await SkillTransferVerificationSupport.VerifyOneTurnInhibitionAndZeroResidualUninstallAsync(hostB, brainB, gateB, perceptionB, masteryB, behaviorHostB, installStoreB, Ct);
    }
}
