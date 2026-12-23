using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Calls;

public sealed record CallStarted(string CallId, string SpaceId, string[] Participants) : Signal;

public sealed record CallAudioSegment(string CallId, string SpeakerId, string FastCdcCid, string TranscriptHint) : Signal;

public sealed record SpeechTranscribed(string CallId, string SpeakerId, string Text, string AudioCid) : Signal;

public sealed record CallEnded(string CallId, TimeSpan Duration) : Signal;

public sealed record CallTranscriptFlushed(string CallId, int SegmentCount) : Signal;

public sealed class LiveTranscribeNeuron(NeuronId id) : INeuron
{
    private readonly Dictionary<string, int> _segmentCounts = new(StringComparer.Ordinal);

    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            switch (signals.Span[i])
            {
                case CallStarted started:
                    _segmentCounts[started.CallId] = 0;
                    break;
                case CallAudioSegment seg:
                    _segmentCounts[seg.CallId] = _segmentCounts.GetValueOrDefault(seg.CallId) + 1;
                    yield return new SpeechTranscribed(seg.CallId, seg.SpeakerId, seg.TranscriptHint, seg.FastCdcCid);
                    break;
                case CallEnded ended:
                    var count = _segmentCounts.GetValueOrDefault(ended.CallId);
                    _ = _segmentCounts.Remove(ended.CallId);
                    yield return new CallTranscriptFlushed(ended.CallId, count);
                    break;
            }
        }

        await Task.CompletedTask;
    }
}
