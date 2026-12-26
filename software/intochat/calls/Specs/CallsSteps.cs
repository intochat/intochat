using IntoChat.Sdk.Identity.Access;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Calls.Specs;

[Binding]
public sealed class CallsSteps : IAsyncDisposable
{
    private SoftwareTestHarness<CallsSoftware>? _harness;
    private string _brain = "alice";
    private CallRoomSnapshot? _snapshot;
    private CallRoomInvite? _invite;
    private CallArchiveItem[]? _archiveItems;

    [Given("a Calls test runtime for brain {string}")]
    public async Task GivenCallsRuntime(string brainId)
    {
        _brain = brainId;
        _harness = await SoftwareTestHarness<CallsSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: brainId,
            configureFakes: services => services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()));
    }

    [When("the owner configures room {string} for conversation {string}")]
    public async Task WhenOwnerConfiguresRoom(string roomId, string conversationId)
    {
        using var scope = EnterOwner();
        var room = _harness!.Get<ICallRoom>(roomId);
        _snapshot = await room.ConfigureAsync(conversationId, includeIno: false);
    }

    [When("participant {string} joins room {string}")]
    public async Task WhenParticipantJoins(string participantId, string roomId)
    {
        using var scope = EnterOwner();
        var room = _harness!.Get<ICallRoom>(roomId);
        var joined = await room.JoinAsync("conv-1", participantId, participantId, isHuman: true);
        _snapshot = joined.Snapshot;
    }

    [When("participant {string} leaves room {string}")]
    public async Task WhenParticipantLeaves(string participantId, string roomId)
    {
        using var scope = EnterOwner();
        var room = _harness!.Get<ICallRoom>(roomId);
        await room.LeaveAsync(participantId);
        _snapshot = await room.GetSnapshotAsync();
    }

    [Then("room {string} has {int} active participant")]
    [Then("room {string} has {int} active participants")]
    public void ThenRoomHasActiveParticipants(string roomId, int expectedCount)
    {
        Assert.NotNull(_snapshot);
        Assert.Equal(roomId, _snapshot!.RoomId);
        Assert.Equal(expectedCount, _snapshot.Participants.Length);
    }

    [When("the owner creates an invite for room {string}")]
    public async Task WhenOwnerCreatesInvite(string roomId)
    {
        using var scope = EnterOwner();
        var room = _harness!.Get<ICallRoom>(roomId);
        _invite = await room.IssueInviteAsync("conv-invite", $"{_brain}.{roomId}.secret123", TimeProvider.System.GetUtcNow().AddHours(1));
    }

    [Then("the invite code is non-empty")]
    public void ThenInviteCodeIsNonEmpty()
    {
        Assert.NotNull(_invite);
        Assert.False(string.IsNullOrWhiteSpace(_invite!.Code));
    }

    [When("the owner saves an archived call {string} for conversation {string}")]
    public async Task WhenOwnerSavesArchivedCall(string callId, string conversationId)
    {
        using var scope = EnterOwner();
        var archive = _harness!.Get<ICallArchive>(ICallArchive.DefaultKey);
        var now = TimeProvider.System.GetUtcNow();
        var record = new CallRecordDto(
            callId,
            _brain,
            conversationId,
            now.AddMinutes(-5),
            now,
            "audio",
            [new CallRecordParticipantDto(_brain, "owner", "Alice", CallRecordParticipantDto.RoleHost)],
            [],
            "Completed call summary");
        await archive.SaveHostedAsync(record, []);
    }

    [Then("the call archive lists {int} record including {string}")]
    public async Task ThenCallArchiveLists(int expectedCount, string expectedCallId)
    {
        using var scope = EnterOwner();
        var archive = _harness!.Get<ICallArchive>(ICallArchive.DefaultKey);
        _archiveItems = await archive.ListAsync();
        Assert.Equal(expectedCount, _archiveItems.Length);
        Assert.Contains(_archiveItems, item => item.CallId == expectedCallId);
    }

    private IDisposable EnterOwner()
        => OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId(_brain), "owner"));

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
