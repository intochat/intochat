using IntoChat.Apps.WorkspaceApps;

namespace IntoChat.Calculator.Tests.Unit;

public sealed class CalculatorPackageFacts
{
    [Fact]
    public async Task EngineEvaluatesExpressionAndAppRenders()
    {
        var engine = new CalculatorEngineNeuron();
        var entry = await engine.Evaluate("2 + 3 * 4", TestContext.Current.CancellationToken);
        var app = new CalculatorApp();

        Assert.Equal("14", entry.FormattedResult);
        Assert.NotNull(app.Render());
        Assert.Equal("calculator", CalculatorPackage.SoftwareId.Name);
        Assert.Equal("intochat", CalculatorPackage.SoftwareId.Owner);
    }
}
