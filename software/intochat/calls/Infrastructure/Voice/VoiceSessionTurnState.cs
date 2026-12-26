using System.Text;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal sealed class VoiceSessionTurnState
{
    private readonly Lock _gate = new();
    private readonly StringBuilder _textReply = new();
    private readonly StringBuilder _transcriptReply = new();
    private readonly List<FunctionCallContent> _pendingToolCalls = [];
    private string? _heard;
    private string? _heardSpeaker;
    private string? _replyTurnId;
    private long _boundEpoch;
    private double _queuedAudioMs;
    private bool _delegatedToBrain;

    public void SetHeard(string heard, string? speakerId = null, bool resetReply = false)
    {
        lock (_gate)
        {
            if (resetReply) { ResetUnlocked(); }
            _heard = heard;
            _heardSpeaker = speakerId;
        }
    }

    public long BindOrReadEpoch(long floorEpoch)
    {
        lock (_gate)
        {
            if (_boundEpoch == 0) { _boundEpoch = floorEpoch; }
            return _boundEpoch;
        }
    }

    public void AddQueuedAudio(int pcmByteCount, int sampleRate)
    {
        if (sampleRate <= 0 || pcmByteCount < 2) { return; }
        lock (_gate) { _queuedAudioMs += pcmByteCount / 2.0 * 1000.0 / sampleRate; }
    }

    public string? PeekHeard() { lock (_gate) { return _heard; } }
    public string? PeekHeardSpeaker() { lock (_gate) { return _heardSpeaker; } }
    public void MarkDelegatedToBrain() { lock (_gate) { _delegatedToBrain = true; } }

    public void AddPendingToolCalls(IEnumerable<FunctionCallContent> calls)
    {
        lock (_gate) { _pendingToolCalls.AddRange(calls); }
    }

    public FunctionCallContent[] TakePendingToolCalls()
    {
        lock (_gate)
        {
            var calls = _pendingToolCalls.ToArray();
            _pendingToolCalls.Clear();
            return calls;
        }
    }

    public string EnsureReplyTurnId(string prefix, ref int turnCounter)
    {
        lock (_gate) { return _replyTurnId ??= $"{prefix}-{++turnCounter}"; }
    }

    public string AppendText(string delta)
    {
        lock (_gate)
        {
            _textReply.Append(delta);
            return _textReply.ToString().Trim();
        }
    }

    public string? AppendTranscript(string delta)
    {
        lock (_gate)
        {
            _transcriptReply.Append(delta);
            return _textReply.Length == 0 ? _transcriptReply.ToString().Trim() : null;
        }
    }

    public (string PartialReply, string? ReplyTurnId, int TotalQueuedMs) InterruptAndSnapshot()
    {
        lock (_gate)
        {
            var partial = (_textReply.Length > 0 ? _textReply : _transcriptReply).ToString().Trim();
            var turnId = _replyTurnId;
            var totalMs = (int)Math.Round(_queuedAudioMs);
            ResetUnlocked();
            return (partial, turnId, totalMs);
        }
    }

    public void Reset() { lock (_gate) { ResetUnlocked(); } }

    public (string? Heard, string Reply, bool DelegatedToBrain, string? ReplyTurnId, long Epoch) Complete()
    {
        lock (_gate)
        {
            var result = (
                _heard,
                (_textReply.Length > 0 ? _textReply : _transcriptReply).ToString().Trim(),
                _delegatedToBrain,
                _replyTurnId,
                _boundEpoch);
            ResetUnlocked();
            return result;
        }
    }

    private void ResetUnlocked()
    {
        _heard = null;
        _heardSpeaker = null;
        _replyTurnId = null;
        _boundEpoch = 0;
        _queuedAudioMs = 0;
        _textReply.Clear();
        _transcriptReply.Clear();
        _delegatedToBrain = false;
        _pendingToolCalls.Clear();
    }
}
