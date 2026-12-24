using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Memory;

public sealed record UtteranceObserved(string CallId, string SpeakerId, string Text, DateTimeOffset TimestampUtc) : Signal;

public sealed record MemoryWindowFlushRequested(string CallId) : Signal;

public sealed record MemoryDeltaEnvelopeCommitted(string CallId, int UtteranceCount, string CombinedText) : Signal;

public sealed class WindowedMemoryNeuron(NeuronId id) : INeuron
{
    private static readonly TimeSpan WindowDuration = TimeSpan.FromSeconds(90);
    private readonly List<UtteranceObserved> _buffer = [];
    private DateTimeOffset? _windowStart;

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
                    yield return FlushBuffer(utterance.CallId);
                }
            }
            else if (signals.Span[i] is MemoryWindowFlushRequested flush && _buffer.Count > 0)
            {
                yield return FlushBuffer(flush.CallId);
            }
        }

        await Task.CompletedTask;
    }

    private MemoryDeltaEnvelopeCommitted FlushBuffer(string callId)
    {
        var count = _buffer.Count;
        var combined = string.Join("\n", _buffer.Select(u => $"{u.SpeakerId}: {u.Text}"));
        _buffer.Clear();
        _windowStart = null;
        return new MemoryDeltaEnvelopeCommitted(callId, count, combined);
    }
}
