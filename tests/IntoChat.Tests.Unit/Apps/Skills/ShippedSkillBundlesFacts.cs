using IntoChat.Apps.Skills;
using IntoChat.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Apps.Skills;

public sealed partial class ShippedSkillBundlesFacts
{
    [Fact]
    public void AllFiveShippedSkills_AreSignedSafeMiniGraphs_WithCalibratedVennHeads_32FoilRules_AndValidCSharpCircuits()
    {
        var all = ShippedSkillCatalog.MicroModels;
        Assert.Equal(5, all.Count);
        Assert.Equal(2, ShippedSkillCatalog.CapabilityPacks.Count);
        Assert.Equal(7, ShippedSkillCatalog.All.Count);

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
    public void ShippedSkillRegistration_IsStrictlyIdempotent_YieldingExact5MicroModelsAnd3CapabilityPacks()
    {
        var services = new ServiceCollection();
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        IntoChat.Apps.ShellModule.ConfigureServices(services, config);
        IntoChat.Apps.ShellModule.RegisterServices(services);
        ShippedSkillCatalog.Register(services);
        ShippedSkillCatalog.Register(services);

        using var sp = services.BuildServiceProvider();
        var skills = sp.GetServices<BuiltInSkillRegistration>().ToArray();
        Assert.Equal(7, skills.Length);
        Assert.Equal(7, skills.Select(static s => s.Bundle.Manifest.SkillId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(7, skills.Count(static s => s.Bundle.Expertise is not null));
        Assert.Equal(0, skills.Count(static s => s.Bundle.Expertise is null));

        AssertGuardianDigestBackwardCompatibility();
    }
}
