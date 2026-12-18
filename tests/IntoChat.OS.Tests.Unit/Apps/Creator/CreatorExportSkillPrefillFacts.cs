using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace IntoChat.OS.Apps.Tests.Unit.Creator;

public sealed class CreatorExportSkillPrefillFacts
{
    private static readonly BrainId Brain = new("local");

    private static TestOS CreateOs()
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        AppsModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        var provider = services.BuildServiceProvider();

        return TestOS.Local(o =>
        {
            o.DefaultBrain = Brain;
            o.Services = provider;
        })
        .RegisterCatalog()
        .Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly, [typeof(IntoChat.OS.Modules.UI.UiModule)]);
    }

    [Fact]
    public async Task Open_WithExportSkillPrefix_OpensShareSheetPrefilledForSkill()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        await creator.App.Open(new CreatorOpen("export-skill:weather-brief"));

        Assert.True(creator.App.State.ShareSheet.IsOpen);
        Assert.Equal(1, creator.App.State.ShareSheet.Step);
        Assert.Equal("weather-brief", creator.App.State.ShareSheet.ExperienceId);
    }
}
