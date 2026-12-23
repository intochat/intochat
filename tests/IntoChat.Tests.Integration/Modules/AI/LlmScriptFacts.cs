using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.Web;
using IntoChat.Testing;
using IntoChat.Tests.Integration.Journeys;
using IntoChat.Tests.Support.Fakes;
using IntoChat.Tests.Support.Fakes.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Integration.Modules.AI;

public sealed class LlmScriptFacts
{
    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task TwoTurnScriptCallsWebSearchAndReplies(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var expected = new WebResult("Acme", new Uri("https://acme.test"), "Acme moves freight.");
        var script = LlmScript.New()
            .Turn(t => t.CallsTool("web_search", new { query = "acme", count = 3 }))
            .Turn(t => t.Says("Acme moves freight."));

        await using var os = await Journey.Start(
            kind,
            f => f.WebSearch(s => s.Answer("acme", expected)).Llm(script),
            ct);

        var ada = os.Person("ada");
        var conversation = ChatDefaults.ThreadId(ada.Brain, ConversationId.Parse("main"));
        await IntegrationTestHelpers.SeatAgentAsync(ada.Services, conversation, "assistant", new AgentDefinition(), ada.Caller, ct);

        _ = await IntegrationTestHelpers.SayThreadAsync(ada.Services, conversation, "What does Acme do?", ada.Caller, ct);

        var view = await WaitForRunAsync(os, ada, conversation, expectedRuns: 1, ct);
        var run = Assert.Single(view.Runs);
        Assert.Equal(AgentRunStatus.Completed, run.Status);
        Assert.Equal("Acme moves freight.", run.Reply);

        var assistantEntry = view.Entries.OfType<Said>().Last(e => e.By is Participant.Assistant);
        Assert.Equal("Acme moves freight.", assistantEntry.Text);

        var call = Assert.Single(script.Calls);
        Assert.Equal("web_search", call.Name);
        Assert.Contains("acme", call.ArgumentsJson, StringComparison.Ordinal);
        Assert.Contains("Acme moves freight.", call.ResultText, StringComparison.Ordinal);

        script.ShouldBeFinished();
    }

    [Fact]
    public async Task ExhaustedScriptFailsWithLastUserText()
    {
        var ct = TestContext.Current.CancellationToken;
        var script = LlmScript.New()
            .Turn(t => t.Says("First reply."));

        await using var os = await Journey.Start(
            NeuronRuntimeKind.TestOS,
            f => f.WebSearch().Llm(script),
            ct);

        var ada = os.Person("ada");
        var conversation = ChatDefaults.ThreadId(ada.Brain, ConversationId.Parse("extra"));
        await IntegrationTestHelpers.SeatAgentAsync(ada.Services, conversation, "assistant", new AgentDefinition(), ada.Caller, ct);

        _ = await IntegrationTestHelpers.SayThreadAsync(ada.Services, conversation, "First question.", ada.Caller, ct);
        var firstView = await WaitForRunAsync(os, ada, conversation, expectedRuns: 1, ct);
        Assert.Equal(AgentRunStatus.Completed, Assert.Single(firstView.Runs).Status);
        script.ShouldBeFinished();

        // Direct model request after script is exhausted throws with the last user text.
        var client = os.Runtime.Services.GetRequiredService<IChatClient>();
        var directError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "Direct follow-up?")], cancellationToken: ct));
        Assert.Contains("the script has no turn left; the model was asked: Direct follow-up?", directError.Message, StringComparison.Ordinal);

        // Conversation turn after script is exhausted records the failure message.
        _ = await IntegrationTestHelpers.SayThreadAsync(ada.Services, conversation, "Tell me more about Acme.", ada.Caller, ct);
        var view = await WaitForRunAsync(os, ada, conversation, expectedRuns: 2, ct);
        var failedRun = view.Runs.Last();
        Assert.Equal(AgentRunStatus.Failed, failedRun.Status);
        Assert.NotNull(failedRun.Error);
        Assert.Contains("the script has no turn left; the model was asked: Tell me more about Acme.", failedRun.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ShouldBeFinishedThrowsWhenTurnsRemain()
    {
        var script = LlmScript.New()
            .Turn(t => t.Says("Unused reply."));

        var error = Assert.Throws<InvalidOperationException>(script.ShouldBeFinished);
        Assert.Contains("turn", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static Task<ConversationView> WaitForRunAsync(JourneyOS os, Person person, NeuronId conversation, int expectedRuns, CancellationToken ct)
        => AsyncWait.ForValueAsync(
            () => IntegrationTestHelpers.ReadThreadAsync(person.Services, conversation, caller: person.Caller, ct: ct),
            view => view.Active is null && view.Runs.Length >= expectedRuns,
            timeout: TimeSpan.FromSeconds(15),
            beforeCheck: () => os.Elapse(TimeSpan.FromMilliseconds(250), ct),
            ct: ct);
}
