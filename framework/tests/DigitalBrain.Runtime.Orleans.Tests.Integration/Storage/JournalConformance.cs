using DigitalBrain.Kernel;
using DigitalBrain.Signals;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Storage;

[Signal("test.note")]
public sealed record Note(string Text) : Signal;

[Signal("test.count")]
public sealed record Count(int N) : Signal;

internal interface IJournalTarget : IAsyncDisposable
{
    IBrainJournal Journal { get; }
    IJournalView View { get; }
    Task Reopen();
}

public abstract partial class JournalConformance
{
    protected static readonly BrainId Brain = new("b1");
    protected static readonly NeuronId P = NeuronId.Parse("b1/chat/p");
    protected static readonly NeuronId Q = NeuronId.Parse("b1/chat/q");

    internal abstract Task<IJournalTarget> CreateTargetAsync();

    [Fact]
    public async Task Empty_commit_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var empty = new Commit(P, null, [], null, new Stamp(null, null));
        await Assert.ThrowsAsync<ArgumentException>(() => target.Journal.Append(empty, ct));
    }

    [Fact]
    public async Task State_append_advances_sequence_and_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var bytes = "test data"u8.ToArray();
        var commit = new Commit(P, new StateWrite("state", StateChange.Write, bytes, null), [], null, new Stamp(null, null));
        var result = await target.Journal.Append(commit, ct);

        Assert.Equal(1L, result.Version);
        var record = await target.Journal.ReadRecord(P, "state", ct);
        Assert.NotNull(record);
        Assert.Equal(1L, record.Version);
        Assert.Equal(bytes, record.Bytes.ToArray());
    }

    [Fact]
    public async Task State_read_returns_written_bytes_and_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var record = await target.Journal.ReadRecord(P, "unknown", ct);
        Assert.Null(record);

        var bytes = "state bytes"u8.ToArray();
        await target.Journal.Append(new Commit(P, new StateWrite("data", StateChange.Write, bytes, null), [], null, new Stamp(null, null)), ct);
        record = await target.Journal.ReadRecord(P, "data", ct);
        Assert.NotNull(record);
        Assert.Equal(bytes, record.Bytes.ToArray());
        Assert.Equal(1L, record.Version);
    }

    [Fact]
    public async Task Signal_append_assigns_publisher_sequence_and_brain_position()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var commit = new Commit(P, null, [new Note("sig1")], null, new Stamp(null, null));
        var result = await target.Journal.Append(commit, ct);

        Assert.Equal(1L, result.FirstSequence);
        Assert.Equal(1L, result.FirstPosition.Value);
        Assert.Equal(1L, target.View.Last.Value);
    }

    [Fact]
    public async Task Multi_signal_append_assigns_contiguous_sequences_and_positions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var c1 = new Commit(P, null, [new Note("a"), new Note("b"), new Note("c")], null, new Stamp(null, null));
        var r1 = await target.Journal.Append(c1, ct);
        Assert.Equal(1L, r1.FirstSequence);
        Assert.Equal(1L, r1.FirstPosition.Value);
        Assert.Equal(3L, target.View.Last.Value);

        var c2 = new Commit(P, null, [new Note("d"), new Note("e")], null, new Stamp(null, null));
        var r2 = await target.Journal.Append(c2, ct);
        Assert.Equal(4L, r2.FirstSequence);
        Assert.Equal(4L, r2.FirstPosition.Value);
        Assert.Equal(5L, target.View.Last.Value);
    }

    [Fact]
    public async Task Stale_state_version_refuses_the_whole_commit_and_throws_StaleVersionException()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var commit = new Commit(P, new StateWrite("state", StateChange.Write, "data"u8.ToArray(), Expected: 99), [new Note("sig")], null, new Stamp(null, null));
        await Assert.ThrowsAsync<StaleVersionException>(() => target.Journal.Append(commit, ct));
    }

    [Fact]
    public async Task Stale_cursor_version_refuses_the_whole_commit_and_throws_StaleVersionException()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var commit = new Commit(P, null, [new Note("sig")], new CursorMove("cursor", "move"u8.ToArray(), Expected: 99), new Stamp(null, null));
        await Assert.ThrowsAsync<StaleVersionException>(() => target.Journal.Append(commit, ct));
    }

    [Fact]
    public async Task Refused_commit_consumes_no_sequence_and_no_position()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var r1 = await target.Journal.Append(new Commit(P, new StateWrite("state", StateChange.Write, "first"u8.ToArray(), null), [], null, new Stamp(null, null)), ct);
        Assert.Equal(1L, r1.Version);

        await Assert.ThrowsAsync<StaleVersionException>(() =>
            target.Journal.Append(new Commit(P, new StateWrite("state", StateChange.Write, "bad"u8.ToArray(), Expected: 99), [new Note("s")], null, new Stamp(null, null)), ct));

        var r2 = await target.Journal.Append(new Commit(P, new StateWrite("state", StateChange.Write, "second"u8.ToArray(), Expected: 1L), [], null, new Stamp(null, null)), ct);
        Assert.Equal(2L, r2.Version);
    }

    [Fact]
    public async Task State_signals_and_cursor_commit_atomically_together()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var stateBytes = "state data"u8.ToArray();
        var cursorBytes = Subscriptions.None(P).Encode();
        var commit = new Commit(P,
            new StateWrite("state", StateChange.Write, stateBytes, null),
            [new Note("hello")],
            new CursorMove("cursor", cursorBytes, null),
            new Stamp("trace-1", "cause-1"));

        var result = await target.Journal.Append(commit, ct);
        Assert.Equal(1L, result.Version);
        Assert.Equal(1L, result.FirstSequence);
        Assert.Equal(1L, result.FirstPosition.Value);

        var state = await target.Journal.ReadRecord(P, "state", ct);
        Assert.NotNull(state);
        Assert.Equal(1L, state.Version);

        var cursor = await target.Journal.ReadRecord(P, "cursor", ct);
        Assert.NotNull(cursor);
        Assert.Equal(1L, cursor.Version);

        var page = await target.View.ReadAfter(new Position(0), P, 10, ct);
        Assert.Single(page.Signals);
        Assert.Equal("trace-1", page.Signals[0].Journaled.TraceId);
    }

    [Fact]
    public async Task Multiple_publishers_receive_independent_sequences_and_ordered_brain_positions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var pResult = await target.Journal.Append(new Commit(P, null, [new Note("p1"), new Note("p2")], null, new Stamp(null, null)), ct);
        Assert.Equal(1L, pResult.FirstSequence);
        Assert.Equal(1L, pResult.FirstPosition.Value);

        var qResult = await target.Journal.Append(new Commit(Q, null, [new Note("q1"), new Note("q2")], null, new Stamp(null, null)), ct);
        Assert.Equal(1L, qResult.FirstSequence);
        Assert.Equal(3L, qResult.FirstPosition.Value);

        Assert.Equal(4L, target.View.Last.Value);
        Assert.Equal(2L, target.View.LastOf(P).Value);
        Assert.Equal(4L, target.View.LastOf(Q).Value);
    }

    [Fact]
    public async Task Duplicate_state_writes_with_correct_expected_version_succeed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var target = await CreateTargetAsync();
        var r1 = await target.Journal.Append(new Commit(P, new StateWrite("counter", StateChange.Write, new byte[] { 1 }, null), [], null, new Stamp(null, null)), ct);
        Assert.Equal(1L, r1.Version);

        var r2 = await target.Journal.Append(new Commit(P, new StateWrite("counter", StateChange.Write, new byte[] { 2 }, Expected: 1L), [], null, new Stamp(null, null)), ct);
        Assert.Equal(2L, r2.Version);

        var r3 = await target.Journal.Append(new Commit(P, new StateWrite("counter", StateChange.Write, new byte[] { 3 }, Expected: 2L), [], null, new Stamp(null, null)), ct);
        Assert.Equal(3L, r3.Version);

        var record = await target.Journal.ReadRecord(P, "counter", ct);
        Assert.NotNull(record);
        Assert.Equal(3L, record.Version);
        Assert.Equal(new byte[] { 3 }, record.Bytes.ToArray());
    }
}
