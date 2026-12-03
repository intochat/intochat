using DigitalBrain.Testing.Bdd;
using IntoChat.CreativeStudio;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Bdd.Tests.Unit.Bindings;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.UI;
using IntoChat.SoftwareEngineering;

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
    public async Task AllShippedBehaviorScriptsArePureTopLevelAndUnder100Lines()
    {
        _ = typeof(UiModule).Assembly;
        _ = typeof(IRelateGraph).Assembly;
        _ = typeof(ILinearTeam).Assembly;
        _ = typeof(IMemory).Assembly;
        _ = typeof(IConversation).Assembly;
        _ = typeof(IRoslynSolution).Assembly;
        _ = typeof(IExperienceStore).Assembly;
        _ = typeof(SoftwareEngineeringModule).Assembly;
        _ = typeof(CreativeStudioModule).Assembly;
        _ = typeof(InoBehaviorScripts).Assembly;

        await using var os = DigitalBrain.Testing.TestOS.Local().Register(typeof(AppsModule).Assembly);
        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", new DigitalBrain.BrainId("owner")));
        var host = os.Brain.Get<IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost>();

        var allScripts = InoBehaviorScripts.DefaultScripts
            .Select(static s => (s.ScriptId, Source: InoBehaviorScripts.ReadSource(s.FileName)))
            .Concat(SoftwareEngineeringExperience.Scripts.Select(static s => (s.ScriptId, Source: s.ReadSource())))
            .Concat(CreativeStudioExperience.Scripts.Select(static s => (s.ScriptId, Source: s.ReadSource())))
            .ToArray();

        Assert.NotEmpty(allScripts);

        foreach (var (scriptId, source) in allScripts)
        {
            Assert.False(string.IsNullOrWhiteSpace(source), $"Behavior script '{scriptId}' must not be empty.");
            Assert.DoesNotContain(": IBehaviorScript", source, StringComparison.Ordinal);
            Assert.DoesNotContain("[Neuron", source, StringComparison.Ordinal);

            var lineCount = source.Split('\n').Length;
            Assert.True(lineCount <= 100, $"Expected '{scriptId}' to be <= 100 lines, found {lineCount}.");

            var caps = await host.InspectCapabilities(scriptId, source, Ct);
            Assert.True(
                caps.IsValid,
                $"Expected '{scriptId}' to compile cleanly with valid capabilities. Reasons: {string.Join("; ", caps.ValidationErrors)}");
        }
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
