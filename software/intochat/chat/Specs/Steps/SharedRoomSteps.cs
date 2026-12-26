using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Software.Chat.Contracts;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Chat.Specs.Steps;

[Binding]
public sealed class SharedRoomSteps(ChatWorld world)
{
    [Given("I create a shared room {string} with participant {string} on brain {string}")]
    public async Task GivenCreateSharedRoom(string title, string account, string brain)
    {
        var member = new RoomParticipant(new AccountId(account), new BrainId(brain), account);
        var thread = await world.History.CreateSharedRoomAsync(title, [member], includeRoomOnlyIno: true);
        world.ThreadsByName[title] = thread;
        world.ActiveThread = thread;
    }

    [When("unauthorized caller {string} on brain {string} tries to post {string}")]
    public async Task WhenUnauthorizedCallerPosts(string account, string brain, string text)
    {
        try
        {
            await world.Conversation(world.ActiveThread!.Id)
                .PostUserMessageAsync(new PostMessageCommand(text, CallerAccount: account, CallerBrainId: brain));
        }
        catch (UnauthorizedAccessException ex)
        {
            world.LastError = ex;
        }
    }

    [Then("the action is rejected as unauthorized")]
    public void ThenRejectedAsUnauthorized()
    {
        Assert.IsType<UnauthorizedAccessException>(world.LastError);
    }

    [When("participant {string} on brain {string} posts {string}")]
    public Task WhenParticipantPosts(string account, string brain, string text)
        => world.Conversation(world.ActiveThread!.Id)
            .PostUserMessageAsync(new PostMessageCommand(text, CallerAccount: account, CallerBrainId: brain));

    [Then("a shared-room-only turn is dispatched to {string}")]
    public void ThenSharedRoomTurnDispatched(string handle)
    {
        var turn = Assert.Single(world.Dispatcher.Dispatched, d => d.Turn.AgentHandle == handle).Turn;
        Assert.False(turn.Authority.IsOwnerTrusted);
    }

    [Then("owner memory and host filesystem are denied on that turn")]
    public void ThenOwnerCapabilitiesDenied()
    {
        var turn = Assert.Single(world.Dispatcher.Dispatched).Turn;
        Assert.False(turn.Authority.AllowsOwnerMemory);
        Assert.False(turn.Authority.AllowsHostFilesystem);
        Assert.False(turn.Authority.AllowsOwnerSecrets);
    }
}
