using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Runtime.Orleans.Storage;

internal sealed partial class OrleansBrainJournal
{
    private delegate bool TryMapSliceItem<T>(SignalBatch<JournaledSignalPayload> entry, int index, long position, long sequence, out T item);

    private bool TryMapPositioned(SignalBatch<JournaledSignalPayload> entry, int idx, long pos, long seq, out PositionedSignal item)
    {
        if (!NeuronId.TryParse(entry.Publisher, out var pubId))
        {
            item = default;
            return false;
        }

        var payload = entry.Signals[idx];
        var journaled = new JournaledSignal(pubId, seq, DecodeOrUnknown(payload), DateTimeOffset.FromUnixTimeMilliseconds(entry.AtUnixMs), payload.TraceId, payload.CausationId);
        item = new PositionedSignal(new Position(pos), payload.Type, journaled);
        return true;
    }

    private bool TryMapTraceSignal(SignalBatch<JournaledSignalPayload> entry, int idx, long pos, string traceId, out JournaledSignal item)
    {
        if (!string.Equals(entry.Signals[idx].TraceId, traceId, StringComparison.Ordinal))
        {
            item = null!;
            return false;
        }

        return TryMapJournaled(entry, idx, pos, keepUnknown: false, out item);
    }

    private bool TryMapJournaled(SignalBatch<JournaledSignalPayload> entry, int idx, long number, bool keepUnknown, out JournaledSignal item)
    {
        if (!NeuronId.TryParse(entry.Publisher, out var pubId))
        {
            item = null!;
            return false;
        }

        var payload = entry.Signals[idx];
        var sig = DecodeOrUnknown(payload);
        if (!keepUnknown && sig is UnknownSignal)
        {
            item = null!;
            return false;
        }

        item = new JournaledSignal(pubId, number, sig, DateTimeOffset.FromUnixTimeMilliseconds(entry.AtUnixMs), payload.TraceId, payload.CausationId);
        return true;
    }

    private (long Floor, long Last, List<T> Items) ReadSignalSlice<T>(
        string? publisherFilter, long since, int limit, bool byPublisherSequence, TryMapSliceItem<T> mapItem)
    {
        lock (_signalLock)
        {
            var (floor, last) = SliceBoundsLocked(publisherFilter, byPublisherSequence);
            var list = new List<T>();
            foreach (var entry in _signals.HeldEntries)
            {
                if (publisherFilter is not null && !string.Equals(entry.Publisher, publisherFilter, StringComparison.Ordinal)) { continue; }
                var maxCursor = (byPublisherSequence ? entry.FirstSignal : entry.FirstPosition) + entry.Signals.Count - 1;
                if (maxCursor <= since) { continue; }
                if (AppendEntrySlice(entry, since, limit, byPublisherSequence, mapItem, list)) { break; }
            }
            return (floor, last, list);
        }
    }

    private (long Floor, long Last) SliceBoundsLocked(string? publisherFilter, bool byPublisherSequence)
    {
        if (publisherFilter is null) { return (BrainWideFloorLocked(), _signals.Position); }
        if (byPublisherSequence) { var mark = _signals.Marks.GetValueOrDefault(publisherFilter); return (mark.Floor, mark.Last); }
        return (_signals.FloorOf(publisherFilter), _signals.LastPositionOf(publisherFilter));
    }

    private static bool AppendEntrySlice<T>(
        SignalBatch<JournaledSignalPayload> entry, long since, int limit, bool byPublisherSequence, TryMapSliceItem<T> mapItem, List<T> list)
    {
        for (var i = 0; i < entry.Signals.Count; i++)
        {
            var pos = entry.FirstPosition + i;
            var seq = entry.FirstSignal + i;
            if ((byPublisherSequence ? seq : pos) <= since) { continue; }
            if (mapItem(entry, i, pos, seq, out var mapped))
            {
                list.Add(mapped);
                if (list.Count >= limit) { return true; }
            }
        }
        return false;
    }
}
