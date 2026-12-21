using DigitalBrain;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Contracts.Decisions;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Apps.Skills;

public sealed partial class ShippedSkillBundlesFacts
{
    private static readonly BrainId ColdBrainB = new("cold-brain-b");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void AllFiveShippedSkills_AreSignedSafeMiniGraphs_WithCalibratedVennHeads_32FoilRules_AndValidCSharpCircuits()
    {
        var all = ShippedSkillCatalog.MicroModels;
        Assert.Equal(5, all.Count);
        Assert.Equal(6, ShippedSkillCatalog.CapabilityPacks.Count);
        Assert.Equal(11, ShippedSkillCatalog.All.Count);

        AssertExpectedMicroModelIds(all);
        foreach (var bundle in all)
        {
            AssertValidMicroModelBundle(bundle);
        }

        AssertExpectedCapabilityPacks();
        foreach (var pack in ShippedSkillCatalog.CapabilityPacks)
        {
            AssertValidCapabilityPackBundle(pack);
        }
    }

    [Fact]
    public async Task CodebaseGuardian_HasTwoCalibratedVennHeads_AndCatchesSwallowDb0050AotAndAnemicAntiPatterns()
    {
        var guardian = CodebaseGuardianSkill.Bundle;
        Assert.Equal(2, guardian.CompiledHeads.Length);
        Assert.Contains(guardian.CompiledHeads, static h => h.Domain == CodebaseGuardianSkill.IdiomDomain);
        Assert.Contains(guardian.CompiledHeads, static h => h.Domain == CodebaseGuardianSkill.ReviewDomain);

        var blobs = guardian.WeightBlobs.ToDictionary(static b => b.CasSha256, StringComparer.OrdinalIgnoreCase);
        var idiomHead = DeserializeHead(guardian, CodebaseGuardianSkill.IdiomDomain, blobs);
        var reviewHead = DeserializeHead(guardian, CodebaseGuardianSkill.ReviewDomain, blobs);
        var perception = new EntityPerceptionService();

        await AssertReviewProbesAsync(perception, reviewHead);

        var spanVec = (await perception.InspectCodeTaskAsync(string.Empty, "Use Span<float> TensorPrimitives.CosineSimilarity zero-alloc buffer", Ct)).Vector;
        var idiomRes = idiomHead.Evaluate(spanVec);
        Assert.False(idiomRes.Abstained);
        Assert.Equal("use-span-tensor-zero-alloc", idiomRes.ChosenAction);
    }

    [Fact]
    public async Task ColdBrainB_MasteringGuardianAndArchitect_AchievesOver80PercentTurn1HeldOutPassAt1()
    {
        await using var os = CreateColdBrainOs();
        using var person = os.Edge.Enter(os.Edge.Person("bob", "acct-bob", ColdBrainB));
        var mastery = os.Brain.Get<ISkillMastery>();
        var gRes = await mastery.MasterAsync(CodebaseGuardianSkill.Bundle, CodebaseGuardianSkill.Bundle.Sha256, Ct);
        var aRes = await mastery.MasterAsync(SeniorCSharpDddArchitectSkill.Bundle, SeniorCSharpDddArchitectSkill.Bundle.Sha256, Ct);
        Assert.True(gRes.Succeeded, gRes.Error);
        Assert.True(aRes.Succeeded, aRes.Error);

        var gate = os.Brain.Get<IDecisionGate>();
        var perception = os.Brain.Get<IEntityPerception>();
        var passed = await EvaluateHeldOutPassCountAsync(perception, gate);
        var passAt1 = (double)passed / HeldOutCases.Length;
        Assert.True(passAt1 >= 0.80, $"Cold Brain B Turn-1 Held-Out Pass@1 expected >= 80%, got {passAt1:P1} ({passed}/{HeldOutCases.Length}).");
    }

    [Fact]
    public void ShippedSkillRegistration_IsStrictlyIdempotent_YieldingExact5MicroModelsAnd3CapabilityPacks()
    {
        var services = new ServiceCollection();
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        IntoChat.OS.Apps.ShippedShellAppsModule.ConfigureServices(services, config);
        IntoChat.OS.Apps.ShippedShellAppsModule.RegisterServices(services);
        IntoChat.CreativeStudio.CreativeStudioModule.ConfigureServices(services, config);
        IntoChat.SoftwareEngineering.SoftwareEngineeringModule.ConfigureServices(services, config);
        ShippedSkillCatalog.Register(services);
        ShippedSkillCatalog.Register(services);

        using var sp = services.BuildServiceProvider();
        var skills = sp.GetServices<ShippedSkillRegistration>().ToArray();
        Assert.Equal(13, skills.Length);
        Assert.Equal(13, skills.Select(static s => s.Bundle.Manifest.SkillId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(5, skills.Count(static s => s.Bundle.CompiledHeads.Length > 0));
        Assert.Equal(8, skills.Count(static s => s.Bundle.CompiledHeads.Length == 0));

        AssertGuardianDigestBackwardCompatibility();
    }
}
