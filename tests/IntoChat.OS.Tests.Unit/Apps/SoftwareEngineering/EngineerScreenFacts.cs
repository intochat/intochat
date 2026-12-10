using DigitalBrain;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.SoftwareEngineering;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Apps.SoftwareEngineering;

public sealed class EngineerScreenFacts
{
    private static readonly BrainId OwnerBrain = new("owner-engineer");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EngineerScreenRendersAllFourModesAndHandlesModeSwitching()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register<EngineerScreen>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.engineer", "default"));
        var initial = await screen.Open();
        Assert.NotNull(initial);

        var initialJson = System.Text.Json.JsonSerializer.Serialize(initial);
        Assert.Contains("Flow", initialJson, StringComparison.Ordinal);
        Assert.DoesNotContain("specialist-chat", initialJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SPECIALIST INSPECTOR", initialJson, StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swe.engineer.set-mode", System.Text.Json.JsonSerializer.SerializeToElement(new SetEngineerMode(EngineerMode.Architecture))));
        var arch = await screen.Read();
        Assert.NotNull(arch);
        Assert.Contains("Architecture", System.Text.Json.JsonSerializer.Serialize(arch), StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swe.engineer.set-mode", System.Text.Json.JsonSerializer.SerializeToElement(new SetEngineerMode(EngineerMode.Code))));
        var code = await screen.Read();
        Assert.NotNull(code);
        Assert.Contains("Semantic Diff", System.Text.Json.JsonSerializer.Serialize(code), StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swe.engineer.set-mode", System.Text.Json.JsonSerializer.SerializeToElement(new SetEngineerMode(EngineerMode.Qa))));
        var qa = await screen.Read();
        Assert.NotNull(qa);
        Assert.Contains("QA", System.Text.Json.JsonSerializer.Serialize(qa), StringComparison.Ordinal);
    }
}
