using IntoChat.OS.Kernel.DevUI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Apps.Tests.Integration.Ino;

// DevUI's ino agent on a real silo: the caller's current conversation, a watch on the caller's brain, and the one shared client
// that follows the run Say returns.
[Collection(nameof(InoSiloCollection))]
public sealed class DevUIInoSiloFacts(InoSiloFixture fixture)
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DevUiStreamsOneTurnOfTheCallersCurrentConversation()
    {
        var brain = fixture.NewBrain("devui");
        using var _ = fixture.AsPerson(brain);
        var (conversation, _) = await DevUIHosting.CurrentConversation(fixture.Services);
        await conversation.Seat("ino", new AgentDefinition { Instructions = "devui" });
        var held = fixture.Model.Hold("Hi from the silo.");

        using var client = ConversationChatClient.PerTurn(_ => DevUIHosting.CurrentConversation(fixture.Services));
        var response = client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello from devui")], cancellationToken: Ct);
        await held.Entered.WaitAsync(Within, Ct);
        held.Release();

        Assert.Equal("Hi from the silo.", (await response.WaitAsync(Within, Ct)).Text);
        var view = await conversation.Read();
        Assert.Equal(["hello from devui", "Hi from the silo."], view.Entries.OfType<Said>().Select(static s => s.Text));
        Assert.Null(view.Active);
    }
}
