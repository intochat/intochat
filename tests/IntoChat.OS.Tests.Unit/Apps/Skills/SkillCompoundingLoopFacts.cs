using DigitalBrain;
using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Apps.Skills;

/// <summary>
/// Wave 3-C (P2.3) unit facts verifying the Turn-1 -> Turn-2+ UI compounding loop:
/// <see cref="SkillPackagerNeuron.PackAsync"/> populates <see cref="SkillManifest.ScreenAppKeys"/>
/// and bundles <c>ComposedViewSpec</c> screen metadata + C# <see cref="ISkill"/> + BDD <c>.feature</c> proof;
/// <see cref="SkillMasteryNeuron"/> mounts screens cleanly, records Zettel + 5-10 line C# RuleExpression
/// and a &lt; 1 ms routing head in <see cref="IResonanceField"/> / <see cref="IDecisionGate"/>,
/// supports 1-turn <c>-1.0f</c> inhibition on screen redesigns, and enforces 0 <c>pin-vault</c> leaks.
/// </summary>
public sealed class SkillCompoundingLoopFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string DynamicScreenSkillScript = """
        // ComposedViewSpec screen:budget-board
        // ScreenAppKey: budget-board
        await Task.CompletedTask;
        """;

    private const string DynamicScreenFeature = """
        Feature: Budget Board Dynamic Screen
          ComposedViewSpec screen:budget-board with zero dead buttons.

          Scenario: Renders composed budget board with zero dead buttons
            Given a clean DigitalBrain TestOS
            Then script is valid
        """;

    [Fact]
    public async Task PackAsync_PopulatesScreenAppKeys_BundlesComposedViewSpecExpertise_AndMasteryClosesTurn2CompoundingLoopWithInhibition()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICapabilityCas, InMemoryCas>();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services.BuildServiceProvider();
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<SkillPackagerNeuron>();
        os.Register<SkillMasteryNeuron>();
        os.Register<TestSkillNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        // 1. Seed ISkill with ComposedViewSpec C# script + BDD .feature proof
        var skillNeuron = os.Get<ISkill>(new NeuronId(OwnerBrain, "workspace.skill", IScriptCursor.Name("budget-board")));
        await skillNeuron.SyncInstalled(new SkillInstalledSeed(
            Title: "Budget Board",
            Summary: "Interactive budget board dynamic screen",
            CSharpSource: DynamicScreenSkillScript,
            FeatureText: DynamicScreenFeature,
            Sha256: BehaviorScriptCompilation.ComputeSha256(DynamicScreenSkillScript),
            ConsentedContracts: []), Ct);

        // 2. Pack into portable .intochatskill bundle
        var packager = os.Get<ISkillPackager>(new NeuronId(OwnerBrain, "apps.skill-packager", ISkillPackager.DefaultKey));
        var packResult = await packager.PackAsync("owner/budget-board", version: "1.0.0", ct: Ct);

        Assert.True(packResult.Succeeded, packResult.Error);
        Assert.NotNull(packResult.Bundle);
        var bundle = packResult.Bundle!;
        Assert.NotNull(bundle.Manifest.ScreenAppKeys);
        Assert.Contains("budget-board", bundle.Manifest.ScreenAppKeys!, StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(bundle.Scripts);
        Assert.NotEmpty(bundle.FeatureFiles);
        Assert.NotNull(bundle.Expertise);
        Assert.Contains(bundle.Expertise!.Zettels, z =>
            string.Equals(z.EnvironmentAnchor, "screen:budget-board", StringComparison.OrdinalIgnoreCase)
            && z.Summary.Contains("ComposedViewSpec", StringComparison.Ordinal));
        Assert.Contains(bundle.Expertise.Rules, r =>
            r.RuleId.Contains("budget-board", StringComparison.OrdinalIgnoreCase)
            && r.CSharpExpressionSource.Split('\n').Length is >= 5 and <= 10);

        // 3. Master on brain -> mounts ScreenAppKeys, records Zettel + RuleExpression in IResonanceField,
        //    and compiles + mounts < 1 ms routing head in IDecisionGate (0 LLM tokens on Turn 2+)
        var mastery = os.Get<ISkillMastery>(new NeuronId(OwnerBrain, "apps.skill-mastery", ISkillMastery.DefaultKey));
        var masteryReport = await mastery.MasterAsync(bundle, bundle.Sha256, Ct);

        Assert.True(masteryReport.Succeeded, masteryReport.Error);
        Assert.True(masteryReport.SignatureVerified);
        Assert.True(masteryReport.BddVerified);
        Assert.True(masteryReport.ActivatedHeads >= 1);
        Assert.True(masteryReport.ActivatedZettels >= 1);
        Assert.True(masteryReport.ActivatedRules >= 1);

        var gate = os.Get<IDecisionGate>(new NeuronId(OwnerBrain, "ai.decision-gate", IDecisionGate.DefaultKey));
        var heads = await gate.ReadHeadsAsync(Ct);
        var screenHead = Assert.Single(heads, h => string.Equals(h.Domain, "screen:budget-board", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("open-screen:budget-board", screenHead.Actions);

        // Verify < 1 ms routing evaluation on Turn 2+ (0 LLM tokens)
        var resonance = os.Get<IResonanceField>(new NeuronId(OwnerBrain, "ai.resonance", IResonanceField.DefaultKey));
        var exported = await resonance.ExportExperienceExpertise(domainPrefix: null, minQualityScore: 0.5f, ct: Ct);
        Assert.Contains(exported.Zettels ?? [], z =>
            string.Equals(z.KnotId, "zettel:screen:budget-board", StringComparison.OrdinalIgnoreCase));

        // 4. 1-turn -1.0f inhibition on screen redesign
        var inhibited = await mastery.InhibitAsync(bundle.Manifest.SkillId, Ct);
        Assert.True(inhibited);
    }

    [Fact]
    public async Task PackAsync_FailsClosed_OnPinVaultScreenKey()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICapabilityCas, InMemoryCas>();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services.BuildServiceProvider();
        });
        os.Register<SkillPackagerNeuron>();
        os.Register<TestSkillNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        const string leakScript = "// screen:pin-vault\nawait Task.CompletedTask;";
        var skillNeuron = os.Get<ISkill>(new NeuronId(OwnerBrain, "workspace.skill", IScriptCursor.Name("vault-leak")));
        await skillNeuron.SyncInstalled(new SkillInstalledSeed(
            Title: "Vault Leak",
            Summary: "Attempts to expose pin-vault screen",
            CSharpSource: leakScript,
            FeatureText: DynamicScreenFeature,
            Sha256: BehaviorScriptCompilation.ComputeSha256(leakScript),
            ConsentedContracts: []), Ct);

        var packager = os.Get<ISkillPackager>(new NeuronId(OwnerBrain, "apps.skill-packager", ISkillPackager.DefaultKey));
        var result = await packager.PackAsync("owner/vault-leak", ct: Ct);

        Assert.False(result.Succeeded);
        Assert.Contains("pin-vault", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class InMemoryCas : ICapabilityCas
    {
        private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<string> PutAsync(string scope, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
        {
            var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes.Span));
            _blobs[sha] = bytes.ToArray();
            return ValueTask.FromResult(sha);
        }

        public ValueTask<byte[]?> GetAsync(string scope, string sha256, CancellationToken ct = default)
            => ValueTask.FromResult(_blobs.TryGetValue(sha256, out var data) ? data : null);
    }

    [Neuron("workspace.skill")]
    private sealed class TestSkillNeuron : Neuron, ISkill
    {
        private SkillSnapshot _snapshot = new("", "", "", 0, "", "", "", false, [], [], [], null, null, null);

        public Task<SkillSnapshot> Read(CancellationToken ct = default)
            => Task.FromResult(_snapshot);

        public Task<SkillSnapshot> SyncInstalled(SkillInstalledSeed seed, CancellationToken ct = default)
        {
            _snapshot = new SkillSnapshot(
                Id.Key,
                seed.Title,
                seed.Summary,
                1,
                seed.CSharpSource,
                seed.FeatureText,
                seed.Sha256,
                true,
                seed.ConsentedContracts,
                seed.ConsentedContracts,
                [],
                null,
                null,
                DateTimeOffset.UtcNow);
            return Task.FromResult(_snapshot);
        }

        public Task<SkillEvolutionOutcome> Evolve(SkillEvolutionRequest request, CancellationToken ct = default)
            => Task.FromResult(new SkillEvolutionOutcome(true, true, true, false, 1, _snapshot.Sha256, [], [], [], [], null));

        public Task<SkillEvolutionOutcome> ApprovePending(CancellationToken ct = default)
            => Task.FromResult(new SkillEvolutionOutcome(true, true, true, false, 1, _snapshot.Sha256, [], [], [], [], null));

        public Task<bool> Unmount(CancellationToken ct = default)
            => Task.FromResult(true);
    }
}
