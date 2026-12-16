using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.UI;
using IntoChat.SoftwareEngineering;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Components.SoftwareEngineering;

public sealed class SoftwareEngineeringComponentFacts
{
    private static void ConfigureScreenBaseline(TestOS os)
    {
        os.RegisterCatalog();
        os.Register(typeof(UiModule).Assembly);
        os.Register(typeof(SoftwareEngineeringModule).Assembly);
    }

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> EngineerOperations
        => ScreenBaseline.Cases(typeof(EngineerScreen), ConfigureScreenBaseline);

    [Theory, MemberData(nameof(EngineerOperations))]
    public Task EngineerScreenBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public void SoftwareEngineeringModule_registers_shipped_experience_without_duplicate_compiled_apps()
    {
        var services = new ServiceCollection();
        SoftwareEngineeringModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var appRegistrations = sp.GetServices<CompiledAppsRegistration>().ToArray();
        Assert.Empty(appRegistrations);

        var skillRegistrations = sp.GetServices<ShippedSkillRegistration>().ToArray();
        Assert.Contains(skillRegistrations, r => r.Bundle.Manifest.SkillId == SoftwareEngineeringSkill.Id);
    }

    [Fact]
    public async Task FeatureCatalog_excludes_swe_screens_from_BootSet_and_Listings_while_keeping_Find_compiled()
    {
        var services = new ServiceCollection();
        SoftwareEngineeringModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var catalog = FeatureCatalog.From(sp);
        var bootSet = await catalog.BootSet();
        var listings = await catalog.Listings();

        foreach (var screenKey in SoftwareEngineeringSkill.ScreenAppKeys)
        {
            Assert.DoesNotContain(bootSet, item => string.Equals(item.Name, screenKey, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(listings, item => string.Equals(item.Name, screenKey, StringComparison.OrdinalIgnoreCase));

            var found = await catalog.Find(ShippedApps.Publisher, screenKey);
            Assert.NotNull(found);
            Assert.Equal(screenKey, found!.Name);
            Assert.False(string.IsNullOrWhiteSpace(found.CompiledType));
        }
    }

    [Fact]
    public void SoftwareEngineeringSkill_bundle_compiles_all_5_scripts_collapses_into_engineer_screen_and_embeds_3_features()
    {
        _ = typeof(UiModule).Assembly;
        _ = typeof(IRelateGraph).Assembly;
        _ = typeof(ILinearTeam).Assembly;
        _ = typeof(IMemory).Assembly;
        _ = typeof(IExperienceStore).Assembly;
        _ = typeof(SoftwareEngineeringModule).Assembly;

        var bundle = SoftwareEngineeringSkill.Bundle;
        Assert.Equal("intochat/software-engineering", bundle.Manifest.SkillId);
        Assert.Equal(64, bundle.Sha256.Length);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var sigErr), sigErr);
        var safety = BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true);
        Assert.True(safety.Passed, string.Join(" | ", safety.Findings));

        string[] expectedScreens = ["engineer"];
        Assert.Equal(expectedScreens, bundle.Manifest.ScreenAppKeys!);

        var appBundle = EngineerScreen.Bundle;
        Assert.Null(appBundle.Manifest.Dock);
        Assert.False(appBundle.Manifest.Studio);
        Assert.Equal(AppLaunch.Maximized, appBundle.Manifest.Launch);

        Assert.Equal(3, bundle.FeatureFiles.Length);
        string[] expectedFeatures = ["swe-intake.feature", "swe-delivery.feature", "swe-qa-release.feature"];
        Assert.Equal(expectedFeatures, bundle.FeatureFiles.Select(static f => f.Path));
        foreach (var feature in bundle.FeatureFiles)
        {
            Assert.NotNull(SoftwareEngineeringSkill.TryReadEmbeddedResource(feature.Path));
            Assert.Contains("Feature:", feature.Content, StringComparison.Ordinal);
            Assert.Contains("Scenario:", feature.Content, StringComparison.Ordinal);
        }

        Assert.Equal(5, bundle.Scripts.Length);
        string[] expectedScriptIds = ["swe/intake", "swe/architect", "swe/scrum-master", "swe/developer", "swe/qa-release"];
        Assert.Equal(expectedScriptIds, bundle.Scripts.Select(static s => s.ScriptId));

        foreach (var script in bundle.Scripts)
        {
            Assert.False(string.IsNullOrWhiteSpace(script.Source));
            Assert.DoesNotContain("FallbackBehavior", script.Source, StringComparison.Ordinal);

            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
            Assert.True(
                compiled.Succeeded && compiled.Errors.Length == 0,
                $"Expected '{script.ScriptId}' to compile with 0 errors, got: {string.Join("; ", compiled.Errors)}");
            Assert.NotEmpty(compiled.AssemblyBytes);
            Assert.NotEmpty(compiled.Capabilities.SubscribedSignals);
        }
    }
}
