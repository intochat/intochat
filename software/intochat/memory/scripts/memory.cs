using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Memory;

public sealed record UtteranceObserved(string CallId, string SpeakerId, string Text, DateTimeOffset TimestampUtc) : Signal;

public sealed record MemoryWindowFlushRequested(string CallId) : Signal;

public sealed record MemoryDeltaEnvelopeCommitted(string CallId, int UtteranceCount, string CombinedText) : Signal;

public sealed class WindowedMemoryNeuron(NeuronId id, ISoftwareStateProvider? store = null) : INeuron
{
    private static readonly SoftwareId OwnerId = new("intochat", "memory");
    private static readonly TimeSpan WindowDuration = TimeSpan.FromSeconds(90);
    private readonly List<UtteranceObserved> _buffer = [];
    private DateTimeOffset? _windowStart;
    private int _envelopeSequence;

    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is UtteranceObserved utterance)
            {
                _windowStart ??= utterance.TimestampUtc;
                _buffer.Add(utterance);
                if (utterance.TimestampUtc - _windowStart.Value >= WindowDuration)
                {
                    yield return await FlushBufferAsync(utterance.CallId, ct);
                }
            }
            else if (signals.Span[i] is MemoryWindowFlushRequested flush && _buffer.Count > 0)
            {
                yield return await FlushBufferAsync(flush.CallId, ct);
            }
        }
    }

    private async ValueTask<MemoryDeltaEnvelopeCommitted> FlushBufferAsync(string callId, CancellationToken ct)
    {
        var count = _buffer.Count;
        var combined = string.Join("\n", _buffer.Select(u => $"{u.SpeakerId}: {u.Text}"));
        _buffer.Clear();
        _windowStart = null;
        _envelopeSequence++;
        if (store is not null)
        {
            await store.WriteAsync(
                OwnerId,
                $"envelopes/{callId}/{_envelopeSequence:D4}",
                Encoding.UTF8.GetBytes(combined),
                ct);
        }

        return new MemoryDeltaEnvelopeCommitted(callId, count, combined);
    }
}
