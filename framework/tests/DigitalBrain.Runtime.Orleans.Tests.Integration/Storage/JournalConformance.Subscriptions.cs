using DigitalBrain.Kernel;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Storage;

public abstract partial class JournalConformance
{
    [Fact]
    public async Task Clear_state_removes_record_and_increments_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        await target.Journal.Append(new Commit(P, new StateWrite("temp", StateChange.Write, new byte[] { 42 }, null), [], null, new Stamp(null, null)), ct);
        Assert.NotNull(await target.Journal.ReadRecord(P, "temp", ct));

        var r2 = await target.Journal.Append(new Commit(P, new StateWrite("temp", StateChange.Clear, ReadOnlyMemory<byte>.Empty, Expected: 1L), [], null, new Stamp(null, null)), ct);
        Assert.Equal(2L, r2.Version);
        Assert.Null(await target.Journal.ReadRecord(P, "temp", ct));
    }

    [Fact]
    public async Task ReadSignals_after_position_returns_exact_signals_in_order()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        await target.Journal.Append(new Commit(P, null, [new Note("one"), new Note("two"), new Note("three")], null, new Stamp(null, null)), ct);

        var pAll = await target.View.ReadAfter(new Position(0), P, 10, ct);
        Assert.Equal(3, pAll.Signals.Count);
        Assert.Equal(new Position(1), pAll.Signals[0].Position);
        Assert.Equal(new Position(2), pAll.Signals[1].Position);
        Assert.Equal(new Position(3), pAll.Signals[2].Position);

        var pAfter2 = await target.View.ReadAfter(new Position(2), P, 10, ct);
        Assert.Single(pAfter2.Signals);
        Assert.Equal(new Position(3), pAfter2.Signals[0].Position);
    }

    [Fact]
    public async Task Reopen_preserves_records_versions_sequences_and_positions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var bytes = "persisted"u8.ToArray();
        await target.Journal.Append(new Commit(P, new StateWrite("perm", StateChange.Write, bytes, null), [new Note("durable")], null, new Stamp(null, null)), ct);

        await target.Reopen();

        var record = await target.Journal.ReadRecord(P, "perm", ct);
        Assert.NotNull(record);
        Assert.Equal(bytes, record.Bytes.ToArray());
        Assert.Equal(1L, record.Version);

        Assert.Equal(1L, target.View.Last.Value);
        var page = await target.View.ReadAfter(new Position(0), P, 10, ct);
        Assert.Single(page.Signals);
    }

    [Fact]
    public void Non_contiguous_journal_replay_throws_InvalidDataException()
    {
        var journal = new Journal<string>();
        var entry1 = new JournalEntry<string>(1, "o", null, null, "p", ["s1"], 1, 1, 100);
        journal.Apply(entry1);

        var entryGap = new JournalEntry<string>(3, "o", null, null, "p", ["s2"], 2, 2, 200);
        Assert.Throws<InvalidDataException>(() => journal.Apply(entryGap));
    }

    [Fact]
    public async Task Gap_by_position_with_two_publishers_reported_correctly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        await target.Journal.Append(new Commit(P, null, [new Note("p1"), new Note("p2")], null, new Stamp(null, null)), ct);
        await target.Journal.Append(new Commit(Q, null, [new Note("q1"), new Note("q2")], null, new Stamp(null, null)), ct);

        Assert.Equal(new Position(2), target.View.LastOf(P));
        Assert.Equal(new Position(4), target.View.LastOf(Q));
    }

    [Fact]
    public async Task Brain_wide_floor_tracks_highest_trimmed_publisher()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        await target.Journal.Append(new Commit(P, null, [new Note("p1")], null, new Stamp(null, null)), ct);
        Assert.Equal(new Position(0), target.View.FloorOf(null));
        Assert.Equal(new Position(0), target.View.FloorOf(P));
    }

    [Fact]
    public async Task Subscription_index_folded_correctly_from_records_after_replay()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var subs = Subscriptions.None(P).Add(Q, ["test.note"], new Position(0), DateTimeOffset.UtcNow);
        var bytes = subs.Encode();
        await target.Journal.Append(new Commit(P, new StateWrite(Subscriptions.RecordName, StateChange.Write, bytes, null), [], null, new Stamp(null, null)), ct);

        Assert.Contains(target.View.Subscriptions.All, s => s.Subscriber == P);
        Assert.Contains(P, target.View.Subscriptions.Hearing(Q, ["test.note"], _ => typeof(Note)));
    }

    [Fact]
    public async Task Subscription_index_rebuilt_identically_after_restore()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var subs = Subscriptions.None(P).Add(Q, ["test.note"], new Position(5), DateTimeOffset.UtcNow);
        var bytes = subs.Encode();
        await target.Journal.Append(new Commit(P, new StateWrite(Subscriptions.RecordName, StateChange.Write, bytes, null), [], null, new Stamp(null, null)), ct);

        await target.Reopen();

        Assert.Contains(target.View.Subscriptions.All, s => s.Subscriber == P);
        var reloaded = target.View.Subscriptions.All.First(s => s.Subscriber == P);
        Assert.Equal(new Position(5), reloaded.Of(Q)?.Cursor);
    }
}
