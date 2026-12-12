namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal enum FloorPhase
{
    Listening,
    Thinking,
    Speaking,
}

internal readonly record struct FloorTransition(
    long Epoch,
    FloorPhase Phase,
    string? InterruptedItemId = null,
    int TruncateAudioMs = 0);

/// <summary>
/// Domain Aggregate governing turn-taking, monotonic barge-in epochs, Push-to-Ask floor grants,
/// and played-audio cursor tracking so interrupted responses truncate cleanly to what the listener actually heard.
/// </summary>
internal sealed class ConversationFloor(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();

    private long _epoch = 1;
    private FloorPhase _phase = FloorPhase.Listening;
    private string? _activeItemId;
    private long _speakingStartedTicks;
    private double _queuedAudioMs;
    private bool _pushToAskActive;
    private bool _pushToAskLatched;

    public long CurrentEpoch
    {
        get { lock (_gate) { return _epoch; } }
    }

    public FloorPhase Phase
    {
        get { lock (_gate) { return _phase; } }
    }

    public bool IsSpeaking
    {
        get { lock (_gate) { return _phase == FloorPhase.Speaking; } }
    }

    public bool IsAsking
    {
        get { lock (_gate) { return _pushToAskActive; } }
    }

    public FloorTransition BeginThinking()
    {
        lock (_gate)
        {
            _phase = FloorPhase.Thinking;
            _speakingStartedTicks = 0;
            _queuedAudioMs = 0;
            return new FloorTransition(_epoch, FloorPhase.Thinking);
        }
    }

    /// <summary>
    /// Marks outbound assistant audio for <paramref name="epoch"/>. Returns <see langword="false"/> if
    /// a barge-in has already advanced the epoch so stale in-flight PCM chunks are dropped immediately.
    /// </summary>
    public bool TryAcceptOutboundAudio(
        long epoch,
        string? itemId,
        int pcm16ByteCount,
        int sampleRate,
        out bool becameSpeaking)
    {
        var chunkMs = sampleRate > 0 && pcm16ByteCount >= 2
            ? pcm16ByteCount / 2.0 * 1000.0 / sampleRate
            : 0.0;

        lock (_gate)
        {
            if (epoch != _epoch)
            {
                becameSpeaking = false;
                return false;
            }

            becameSpeaking = _phase != FloorPhase.Speaking;
            if (becameSpeaking)
            {
                _phase = FloorPhase.Speaking;
                _speakingStartedTicks = _clock.GetTimestamp();
                _queuedAudioMs = 0;
            }

            if (!string.IsNullOrWhiteSpace(itemId))
            {
                _activeItemId = itemId;
            }

            _queuedAudioMs += chunkMs;
            return true;
        }
    }

    public void CompleteTurn(long epoch)
    {
        lock (_gate)
        {
            if (epoch != _epoch)
            {
                return;
            }

            _phase = FloorPhase.Listening;
            _activeItemId = null;
            _speakingStartedTicks = 0;
            _queuedAudioMs = 0;
        }
    }

    /// <summary>
    /// Atomically advances the floor epoch, drops any in-flight audio from the interrupted turn,
    /// and computes exact played milliseconds for OpenAI <c>conversation.item.truncate</c> and transcript truncation.
    /// </summary>
    public FloorTransition BargeIn()
    {
        lock (_gate)
        {
            var nextEpoch = ++_epoch;
            var interruptedItem = _activeItemId;
            var playedMs = 0;
            if (_phase == FloorPhase.Speaking && _speakingStartedTicks != 0 && _queuedAudioMs > 0)
            {
                var elapsedMs = _clock.GetElapsedTime(_speakingStartedTicks).TotalMilliseconds;
                playedMs = (int)Math.Clamp(elapsedMs, 0.0, _queuedAudioMs);
            }

            _phase = FloorPhase.Listening;
            _activeItemId = null;
            _speakingStartedTicks = 0;
            _queuedAudioMs = 0;
            return new FloorTransition(nextEpoch, FloorPhase.Listening, interruptedItem, playedMs);
        }
    }

    public void Ask(bool active, out FloorTransition? interrupted)
    {
        bool shouldInterrupt;
        lock (_gate)
        {
            _pushToAskActive = active;
            if (active)
            {
                _pushToAskLatched = true;
            }

            shouldInterrupt = active && _phase != FloorPhase.Listening;
        }

        interrupted = shouldInterrupt ? BargeIn() : null;
    }

    /// <summary>True once for the first utterance transcribed during or immediately after a Push-to-Ask press.</summary>
    public bool TakeAskTurn()
    {
        lock (_gate)
        {
            if (_pushToAskActive)
            {
                _pushToAskLatched = false;
                return true;
            }

            if (!_pushToAskLatched)
            {
                return false;
            }

            _pushToAskLatched = false;
            return true;
        }
    }

    /// <summary>
    /// Truncates an assistant reply transcript proportionally to what was actually played before barge-in,
    /// appending an em-dash (<c>—</c>) when cut mid-utterance so captions and call memory reflect reality.
    /// </summary>
    public static string TruncateInterruptedTranscript(string fullText, int playedAudioMs, int totalQueuedAudioMs)
    {
        if (string.IsNullOrWhiteSpace(fullText))
        {
            return string.Empty;
        }

        var trimmed = fullText.Trim();
        if (totalQueuedAudioMs <= 0 || playedAudioMs >= totalQueuedAudioMs)
        {
            return trimmed;
        }

        if (playedAudioMs <= 80)
        {
            return string.Empty;
        }

        var ratio = Math.Clamp((double)playedAudioMs / totalQueuedAudioMs, 0.05, 1.0);
        var targetChars = Math.Max(1, (int)Math.Round(trimmed.Length * ratio));
        if (targetChars >= trimmed.Length)
        {
            return trimmed;
        }

        // Snap backward to a word boundary when nearby so we don't slice words in half.
        var cut = targetChars;
        while (cut > 0 && !char.IsWhiteSpace(trimmed[cut - 1]) && targetChars - cut < 12)
        {
            cut--;
        }

        var slice = (cut > 0 ? trimmed[..cut] : trimmed[..targetChars]).TrimEnd(' ', ',', ';', ':');
        return slice.Length == 0 ? string.Empty : $"{slice}—";
    }
}
