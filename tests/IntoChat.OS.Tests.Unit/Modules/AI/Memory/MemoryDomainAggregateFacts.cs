using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Memory;

/// <summary>
/// Pure sub-millisecond DDD unit tests for <see cref="MemoryEntryNeuronState"/>, <see cref="PersonalMemoryCatalogState"/>,
/// and <see cref="MemoryProjectionBuilder"/> — zero <c>TestOS</c>, zero <c>ServiceCollection</c>, zero <c>EdgeAuthority</c>.
/// </summary>
public sealed class MemoryDomainAggregateFacts
{
    private static readonly DateTimeOffset Now = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Actor Owner = new Actor.Person("owner", "owner");
    private static readonly Actor Agent = new Actor.Agent(new Actor.Person("owner", "owner"));

    [Fact]
    public void MemoryId_normalizes_keys_and_rejects_blank_values()
    {
        Assert.False(MemoryId.TryParse("   ", out _));
        var id = new MemoryId("  conv/team room#1  ");
        Assert.Equal("conv_team_room_1", id.Value);
    }

    [Fact]
    public void Agent_cannot_overwrite_or_forget_standing_owner_rule()
    {
        var id = new MemoryId("rule:crisp");
        var created = new MemoryEntryNeuronState().DecideRecord(
            id,
            new MemoryEntryWrite(
                Kind: MemoryEntryKind.Rule,
                Trust: MemoryTrustLevel.OwnerRule,
                Title: "  Crisp Replies  ",
                Summary: "  Always respond concisely.  ",
                OccurredAt: Now),
            Owner,
            Now);

        Assert.True(created.IsAccepted);
        var recordedEvent = Assert.IsType<MemoryEntryRecorded>(Assert.Single(created.Events));
        Assert.Equal("Crisp Replies", recordedEvent.Title);

        var agentOverwrite = created.Next.DecideRecord(
            id,
            new MemoryEntryWrite(
                Kind: MemoryEntryKind.Rule,
                Trust: MemoryTrustLevel.SharedParticipant,
                Title: "Verbose Replies",
                Summary: "Write essays",
                OccurredAt: Now.AddMinutes(1)),
            Agent,
            Now.AddMinutes(1));

        Assert.True(agentOverwrite.IsRefused);
        Assert.Contains(MemoryEntryNeuronState.OwnerOnlyRuleCode, agentOverwrite.Rejection.Rules);

        var agentForget = created.Next.DecideForget(Agent, Now.AddMinutes(2));
        Assert.True(agentForget.IsRefused);
        Assert.Contains(MemoryEntryNeuronState.OwnerOnlyRuleCode, agentForget.Rejection.Rules);

        var ownerForget = created.Next.DecideForget(Owner, Now.AddMinutes(3));
        Assert.True(ownerForget.IsAccepted);
        Assert.IsType<MemoryEntryForgotten>(Assert.Single(ownerForget.Events));
        Assert.Null(ownerForget.Next.ReadActive());
    }

    [Fact]
    public void DecideRecord_merges_transcript_utterances_idempotently_by_TurnId_and_clamps_bounds()
    {
        var id = new MemoryId("conv:main");
        var first = new MemoryEntryNeuronState().DecideRecord(
            id,
            new MemoryEntryWrite(
                Kind: MemoryEntryKind.ChatEpisode,
                Trust: MemoryTrustLevel.OwnerDirect,
                Title: "Main Thread",
                Summary: "",
                OccurredAt: Now,
                Importance: 99,
                Participants: ["Vlad", "vlad", " Ino "],
                Transcript:
                [
                    new MemoryUtterance("turn-1", "u1", "Vlad", true, "Draft v1", Now),
                ]),
            Owner,
            Now).Next!;

        var second = first.DecideRecord(
            id,
            new MemoryEntryWrite(
                Kind: MemoryEntryKind.ChatEpisode,
                Trust: MemoryTrustLevel.OwnerDirect,
                Title: "Main Thread",
                Summary: "Updated summary",
                OccurredAt: Now.AddMinutes(1),
                Transcript:
                [
                    new MemoryUtterance("turn-1", "u1", "Vlad", true, "Draft v1 (edited)", Now),
                    new MemoryUtterance("turn-2", "ino", "Ino", false, "Acknowledged.", Now.AddMinutes(1)),
                ]),
            Agent,
            Now.AddMinutes(1)).Next!;

        Assert.Equal(10, first.ReadActive()!.Importance);
        var record = second.ReadActive()!;
        Assert.Equal(6, record.Importance);
        Assert.Equal(["Vlad", "Ino"], record.Participants);
        Assert.Equal(2, record.Transcript.Length);
        Assert.Equal("Draft v1 (edited)", record.Transcript[0].Text);
        Assert.Equal("Acknowledged.", record.Transcript[1].Text);
    }

    [Fact]
    public void CatalogState_upserts_filters_orders_and_removes_headers_purely()
    {
        var older = new MemoryCatalogHeader("m1", MemoryEntryKind.Fact, MemoryTrustLevel.OwnerDirect, "owner", "Older Fact", "A", 5, Now);
        var newer = new MemoryCatalogHeader("m2", MemoryEntryKind.Rule, MemoryTrustLevel.OwnerRule, "owner", "Standing Rule", "B", 9, Now.AddHours(1));

        var catalog = new PersonalMemoryCatalogState().UpsertHeaders([older, newer]);
        Assert.Equal(1, catalog.Revision);
        Assert.Equal(["m2", "m1"], catalog.Query().Select(static h => h.MemoryId));
        Assert.Equal(["m2"], catalog.Query(kind: "rule").Select(static h => h.MemoryId));

        var (afterRemove, removed) = catalog.RemoveHeader(new MemoryId("m1"));
        Assert.True(removed);
        Assert.Equal(["m2"], afterRemove.Entries.Select(static h => h.MemoryId));
    }

    [Fact]
    public void NullGraphPort_executes_without_exceptions_when_RelateDB_is_unhosted()
    {
        var port = IMemoryGraphPort.NoOp;
        Assert.True(port.ProjectRecordsAsync([], null, null, flush: true, CancellationToken.None).IsCompletedSuccessfully);
        Assert.True(port.DeleteMemoryNodeAsync(new MemoryId("m1"), CancellationToken.None).IsCompletedSuccessfully);
    }
}
