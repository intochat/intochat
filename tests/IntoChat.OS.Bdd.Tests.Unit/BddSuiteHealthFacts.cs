using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Bdd.Tests.Unit.Bindings;

namespace IntoChat.OS.Bdd.Tests.Unit;

public sealed class BddSuiteHealthFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void EmbeddedInoBehaviorScriptsAreAvailable()
    {
        var router = InoBehaviorScripts.ReadSource(InoBehaviorScripts.RouterScript);
        var reply = InoBehaviorScripts.ReadSource(InoBehaviorScripts.ReplyScript);
        var consolidator = InoBehaviorScripts.ReadSource(InoBehaviorScripts.MemoryConsolidatorScript);

        Assert.Contains("Brain.On<UserMessagePosted>", router, StringComparison.Ordinal);
        Assert.Contains("Brain.On<DirectAssistantReplyRequested>", reply, StringComparison.Ordinal);
        Assert.Contains("Brain.On<AssistantReplyPosted>", consolidator, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InMemoryFeatureRunnerExecutesDynamicGherkinFeatureOnTestOs()
    {
        const string featureText = """
            Feature: Dynamic In-Memory Behavior Smoke
              Scenario: User posts standing rule and receives confirmation
                Given a clean DigitalBrain TestOS
                And Default Ino behaviors are active
                When user posts "Always keep responses crisp" in conversation "main"
                Then memory scope "owner" contains owner rule "Always keep responses crisp"
                And signal "conversation.assistant-reply-posted" is journaled
            """;

        var runner = new InMemoryFeatureRunner()
            .RegisterBinding<OsTwinSteps>();

        var result = await runner.RunAsync(featureText, Ct);

        Assert.True(result.Passed, result.Scenarios.FirstOrDefault()?.FailureMessage);
        var scenario = Assert.Single(result.Scenarios);
        Assert.True(scenario.Passed);
        Assert.Equal(5, scenario.Steps.Count);
    }
}
