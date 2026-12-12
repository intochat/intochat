using DigitalBrain.Kernel;

namespace DigitalBrain.Tests.Unit.Kernel;

public sealed class SignalJournalFacts
{
    [Fact]
    public void Append_numbers_publisher_sequences_and_brain_positions_atomically()
    {
        var journal = new SignalJournal<string>();

        var b1 = journal.Append("b1/telegram/bot-1", ["msg-1", "msg-2"], 1_000);
        Assert.Equal(1, b1.BatchSequence);
        Assert.Equal(1, b1.FirstSignal);
        Assert.Equal(1, b1.FirstPosition);
        Assert.Equal(2, journal.Position);
        Assert.Equal(2, journal.LastOf("b1/telegram/bot-1"));
        Assert.Equal(2, journal.LastPositionOf("b1/telegram/bot-1"));

        var b2 = journal.Append("b1/telegram/bot-2", ["fwd-1"], 2_000);
        Assert.Equal(2, b2.BatchSequence);
        Assert.Equal(1, b2.FirstSignal);
        Assert.Equal(3, b2.FirstPosition);
        Assert.Equal(3, journal.Position);
        Assert.Equal(1, journal.LastOf("b1/telegram/bot-2"));
        Assert.Equal(3, journal.LastPositionOf("b1/telegram/bot-2"));
    }

    [Fact]
    public void Trim_and_Restore_preserve_publisher_floors_and_sequence_position_mapping()
    {
        var journal = new SignalJournal<string>();
        journal.Append("b1/chat/p", ["s1", "s2", "s3"], 1_000);
        journal.Append("b1/chat/q", ["q1"], 2_000);

        journal.Trim("b1/chat/p", floorSequence: 2, floorPosition: 2);
        Assert.Equal(2, journal.FloorOf("b1/chat/p"));
        Assert.Equal(2, journal.SequenceAt("b1/chat/p", 2));
        Assert.Equal(3, journal.SequenceAt("b1/chat/p", 3));
        Assert.Equal(3, journal.PositionAt("b1/chat/p", 3));

        var restored = new SignalJournal<string>();
        restored.Restore(
            journal.BatchSequence,
            journal.Position,
            journal.SnapshotMarks(),
            journal.HeldEntries,
            journal.TrimmedRanges,
            journal.SnapshotFloors());

        Assert.Equal(journal.BatchSequence, restored.BatchSequence);
        Assert.Equal(journal.Position, restored.Position);
        Assert.Equal(2, restored.FloorOf("b1/chat/p"));
        Assert.Equal(3, restored.LastOf("b1/chat/p"));
        Assert.Equal(1, restored.LastOf("b1/chat/q"));
        Assert.Equal(3, restored.SequenceAt("b1/chat/p", 3));
    }
}
