using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class CallArchiveFacts
{
    private static readonly BrainId Host = new("owner");
    private static readonly BrainId Alice = new("alice");
    private static readonly DateTimeOffset At = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheHostStoresTheRecordAndOnlyRegisteredParticipantsGetAShare()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = Host);
        os.Register<CallArchiveNeuron>();
        using var hostScope = os.Edge.Enter(os.Edge.Person("owner", "owner", Host));

        var archive = os.Brain.Get<ICallArchive>(ICallArchive.IdOf(Host));
        var shares = CallShares.For(Record(), TimeProvider.System);

        var share = Assert.Single(shares);
        Assert.Equal(Alice.Value, share.ToBrain);
        Assert.Equal(Alice.Value, share.ToAccount);

        await archive.SaveHostedAsync(Record(), shares, Ct);

        var pending = await archive.PendingForAsync(Alice, Ct);
        Assert.Single(pending);
        var stored = await archive.ReadForAsync("call-1", Alice, Ct);
        Assert.NotNull(stored);
        Assert.Equal(2, stored!.Transcript.Length);

        // A brain without a share cannot read the record.
        Assert.Null(await archive.ReadForAsync("call-1", new BrainId("eve"), Ct));
        Assert.Empty(await archive.PendingForAsync(new BrainId("eve"), Ct));

        await archive.MarkDeliveredAsync(share.ShareId, Ct);
        Assert.Empty(await archive.PendingForAsync(Alice, Ct));
    }

    [Fact]
    public async Task AParticipantImportsTheRecordIntoItsOwnArchive()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = Host);
        os.Register<CallArchiveNeuron>();

        var hostScope = os.Edge.Enter(os.Edge.Person("owner", "owner", Host));
        try
        {
            await os.Brain.Get<ICallArchive>(ICallArchive.IdOf(Host)).SaveHostedAsync(
                Record(),
                CallShares.For(Record(), TimeProvider.System),
                Ct);
        }
        finally
        {
            hostScope?.Dispose();
        }

        var aliceScope = os.Edge.Enter(os.Edge.Person("alice", "alice", Alice));
        try
        {
            var local = os.Brain.Get<ICallArchive>(ICallArchive.IdOf(Alice));
            await local.ImportAsync(Record(), Ct);

            var list = await local.ListAsync(10, Ct);
            var item = Assert.Single(list);
            Assert.Equal("call-1", item.CallId);
            Assert.Equal(2, item.LineCount);
            Assert.NotNull(await local.ReadAsync("call-1", Ct));
        }
        finally
        {
            aliceScope?.Dispose();
        }
    }

    [Fact]
    public async Task AHostOnlyArchiveRejectsAnotherBrain()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = Host);
        os.Register<CallArchiveNeuron>();

        using var aliceScope = os.Edge.Enter(os.Edge.Person("alice", "alice", Alice));
        var hostArchive = os.Brain.Get<ICallArchive>(ICallArchive.IdOf(Host));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => hostArchive.ListAsync(10, Ct));
    }

    private static CallRecordDto Record() => new(
        CallId: "call-1",
        HostBrain: Host.Value,
        ConversationId: "main",
        StartedAt: At,
        EndedAt: At.AddMinutes(3),
        Media: "voice",
        Participants:
        [
            new CallRecordParticipantDto(Host.Value, "owner", "Owner", CallRecordParticipantDto.RoleHost),
            new CallRecordParticipantDto(Alice.Value, "alice", "Alice", CallRecordParticipantDto.RoleParticipant),
            new CallRecordParticipantDto(string.Empty, null, "Guest", CallRecordParticipantDto.RoleGuest),
        ],
        Transcript:
        [
            new CallTranscriptLine("t-1", Host.Value, "Owner", "hello", At),
            new CallTranscriptLine("t-2", Alice.Value, "Alice", "hi", At.AddSeconds(1)),
        ],
        Summary: "Voice call · 3 min");
}
