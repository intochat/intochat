// Consolidated by IntoChat OS v1.6 Slice 10.

// Source: Domain/CallAuthority.cs
namespace IntoChat.Software.Calls.Domain
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;

    internal enum CallAct
    {
        Read,
        Join,
        Leave,
        Invite,
        Configure,
        MarkAgentDispatched,
        Summon,
        Signal,
    }

    internal enum CallActor
    {
        Host,
        Participant,
        Invitee,
        Friend,
    }

    internal sealed class CallAuthority(IFriendCheck? roster = null, TimeProvider? clock = null)
    {
        private readonly TimeProvider _clock = clock ?? TimeProvider.System;

        public async Task<CallActor> RequireAsync(
            CallRoomSnapshot? room,
            BrainId host,
            Caller? caller,
            CallAct act,
            string? inviteCode,
            CancellationToken ct)
        {
            if (caller is null || caller.Brain == host) { return CallActor.Host; }

            var account = caller.For?.Account;
            var self = MatchesRoster(room?.Participants, caller.Brain.Value, account);
            var pastAttendee = !self && MatchesRoster(room?.Attendees, caller.Brain.Value, account);

            if (act is CallAct.MarkAgentDispatched) { throw Deny(room, host, act); }
            if (act is CallAct.Summon or CallAct.Signal) { return self ? CallActor.Participant : throw Deny(room, host, act); }
            if (act is CallAct.Leave) { return self || pastAttendee ? CallActor.Participant : throw Deny(room, host, act); }
            if (self && act is CallAct.Read or CallAct.Configure or CallAct.Invite or CallAct.Join) { return CallActor.Participant; }
            if (pastAttendee && act is CallAct.Read) { return CallActor.Participant; }
            if (act is CallAct.Join && IsInviteValid(room, inviteCode)) { return CallActor.Invitee; }
            if (await IsFriendAsync(host, account, caller.Brain, ct).ConfigureAwait(false)) { return CallActor.Friend; }

            throw Deny(room, host, act);
        }

        private static bool MatchesRoster(CallRoomParticipant[]? members, string callerBrain, string? account)
            => members is { Length: > 0 } && members.Any(p =>
                string.Equals(p.Id, callerBrain, StringComparison.Ordinal)
                || (!string.IsNullOrEmpty(account) && string.Equals(p.Id, account, StringComparison.Ordinal)));

        private bool IsInviteValid(CallRoomSnapshot? room, string? code)
            => room is not null
                && !string.IsNullOrWhiteSpace(code)
                && room.Invites.Any(i => string.Equals(i.Code, code.Trim(), StringComparison.Ordinal)
                    && i.ExpiresAtUtc > _clock.GetUtcNow());

        private async Task<bool> IsFriendAsync(BrainId host, string? account, BrainId callerBrain, CancellationToken ct)
        {
            if (roster is null) { return false; }
            if (!string.IsNullOrWhiteSpace(account) && await roster.IsFriend(host, account, ct).ConfigureAwait(false))
            {
                return true;
            }

            return !string.Equals(callerBrain.Value, account, StringComparison.Ordinal)
                && await roster.IsFriend(host, callerBrain.Value, ct).ConfigureAwait(false);
        }

        private static UnauthorizedAccessException Deny(CallRoomSnapshot? room, BrainId host, CallAct act)
            => new($"{act} denied on call '{room?.RoomId ?? host.Value}' for this caller.");
    }
}

// Source: Domain/CallFloor.cs
namespace IntoChat.Software.Calls.Domain
{
    internal sealed class CallFloor
    {
        private int _asking;
        private int _askTurnPending;

        public void Ask(bool active)
        {
            Volatile.Write(ref _asking, active ? 1 : 0);
            if (active) { Volatile.Write(ref _askTurnPending, 1); }
        }

        public bool IsAsking => Volatile.Read(ref _asking) == 1;

        public bool TakeAskTurn() => Interlocked.Exchange(ref _askTurnPending, 0) == 1;
    }
}

// Source: Domain/CallParticipantRole.cs
namespace IntoChat.Software.Calls.Domain
{
    internal enum CallParticipantRole
    {
        Human,
        Assistant,
    }

    internal static class CallParticipantRoleAttributes
    {
        public const string Attribute = "intoChat.role";

        public static string Wire(this CallParticipantRole role) => role switch
        {
            CallParticipantRole.Assistant => "assistant",
            _ => "human",
        };
    }
}

// Source: Domain/CallRoom.cs
namespace IntoChat.Software.Calls.Domain
{
    internal readonly record struct CallId(string Value)
    {
        public static CallId From(string value)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            return new(value.Trim());
        }

        public static CallId Mint() => new($"call-{Guid.CreateVersion7():n}");
    }

    internal readonly record struct ParticipantId(string Value)
    {
        public static ParticipantId From(string value)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            return new(value.Trim());
        }
    }

    internal enum ParticipantKind { Human, Agent }
    internal enum CallMedia { Audio, Video }
    internal enum CallState { Ringing, Active, Ended }

    internal sealed record Participant(ParticipantId Id, string DisplayName, ParticipantKind Kind);
    internal sealed record CallInvite(string Code, DateTimeOffset ExpiresAtUtc);

    internal static class CallInviteCode
    {
        public const char BrainSeparator = '~';

        public static string Format(string hostBrain, CallId roomId, string secret)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hostBrain);
            ArgumentException.ThrowIfNullOrWhiteSpace(secret);
            return $"{hostBrain.Trim()}{BrainSeparator}{roomId.Value}.{secret.Trim()}";
        }

        public static bool TryParse(string? inviteCode, out string hostBrain, out CallId roomId)
        {
            hostBrain = string.Empty;
            roomId = default;
            if (string.IsNullOrWhiteSpace(inviteCode)) { return false; }

            var trimmed = inviteCode.Trim();
            var tilde = trimmed.IndexOf(BrainSeparator, StringComparison.Ordinal);
            if (tilde <= 0) { return false; }

            var brainPart = trimmed[..tilde];
            var remainder = trimmed[(tilde + 1)..];
            var dot = remainder.LastIndexOf('.');
            if (dot <= 0 || dot >= remainder.Length - 1) { return false; }

            var roomPart = remainder[..dot];
            if (string.IsNullOrWhiteSpace(brainPart) || string.IsNullOrWhiteSpace(roomPart)) { return false; }

            hostBrain = brainPart;
            roomId = CallId.From(roomPart);
            return true;
        }
    }

    internal sealed class CallRoomModel
    {
        private readonly Dictionary<ParticipantId, Participant> _participants = [];
        private readonly Dictionary<ParticipantId, Participant> _attendees = [];
        private readonly Dictionary<string, CallInvite> _invites = new(StringComparer.Ordinal);

        public CallRoomModel(
            CallId id,
            string conversationId,
            CallMedia media = CallMedia.Audio,
            bool includeIno = true,
            string? hostBrain = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
            Id = id;
            ConversationId = conversationId;
            Media = media;
            IncludeIno = includeIno;
            HostBrain = string.IsNullOrWhiteSpace(hostBrain) ? null : hostBrain.Trim();
            State = CallState.Ringing;
        }

        public CallId Id { get; }
        public string ConversationId { get; }
        public string? HostBrain { get; private set; }
        public CallMedia Media { get; private set; }
        public bool IncludeIno { get; private set; }
        public bool AgentDispatched { get; private set; }
        public string? AgentDispatchError { get; private set; }
        public CallState State { get; private set; }
        public IReadOnlyCollection<Participant> Participants => _participants.Values;
        public IReadOnlyCollection<Participant> Attendees => _attendees.Values;
        public IReadOnlyCollection<CallInvite> Invites => _invites.Values;
        public int HumanCount => _participants.Values.Count(static p => p.Kind == ParticipantKind.Human);
        public bool IsGroupCall => HumanCount >= 2;

        public void EnableVideo() => Media = CallMedia.Video;
        public void SetIncludeIno(bool includeIno) => IncludeIno = includeIno;

        public void SetHostBrain(string hostBrain)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hostBrain);
            HostBrain = hostBrain.Trim();
        }

        public void SummonAssistant()
        {
            if (IncludeIno && AgentDispatched) { return; }
            IncludeIno = true;
            AgentDispatched = false;
            AgentDispatchError = null;
        }

        public void MarkAgentDispatched(bool dispatched, string? error = null)
        {
            AgentDispatched = dispatched;
            AgentDispatchError = error;
        }

        public CallInvite IssueInvite(string code, DateTimeOffset expiresAtUtc)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(code);
            var invite = new CallInvite(code.Trim(), expiresAtUtc);
            _invites[invite.Code] = invite;
            return invite;
        }

        public bool IsInviteValid(string code, DateTimeOffset nowUtc)
        {
            if (string.IsNullOrWhiteSpace(code) || !_invites.TryGetValue(code.Trim(), out var invite)) { return false; }
            if (invite.ExpiresAtUtc <= nowUtc)
            {
                _invites.Remove(invite.Code);
                return false;
            }
            return true;
        }

        public void RecordAttendee(Participant attendee)
        {
            ArgumentNullException.ThrowIfNull(attendee);
            _attendees[attendee.Id] = attendee;
        }

        public void Join(Participant participant)
        {
            ArgumentNullException.ThrowIfNull(participant);
            _participants[participant.Id] = participant;
            _attendees[participant.Id] = participant;
            State = CallState.Active;
        }

        public void Leave(ParticipantId participantId)
        {
            _participants.Remove(participantId);
            if (_participants.Count == 0) { State = CallState.Ended; }
        }

        public bool ShouldInoRespond(string? transcript, bool pushToAsk, string? assistantHandle = null, int? humanCount = null)
        {
            if (pushToAsk || (humanCount ?? HumanCount) <= 1) { return true; }
            if (string.IsNullOrWhiteSpace(transcript)) { return false; }

            var wake = string.IsNullOrWhiteSpace(assistantHandle)
                ? IntoChat.Sdk.AI.Agents.ChatDefaults.DefaultAgentId
                : assistantHandle.Trim().TrimStart('@').ToLowerInvariant();
            return MatchesWakeAddress(transcript, wake);
        }

        public static bool MatchesWakeAddress(string? transcript, string assistantHandle)
        {
            if (string.IsNullOrWhiteSpace(transcript) || string.IsNullOrWhiteSpace(assistantHandle)) { return false; }

            var wake = assistantHandle.Trim().TrimStart('@').ToLowerInvariant();
            var lower = transcript.Trim().ToLowerInvariant();
            return lower.Contains($"hey {wake}", StringComparison.Ordinal)
                || lower.StartsWith($"{wake},", StringComparison.Ordinal)
                || lower.StartsWith($"{wake} ", StringComparison.Ordinal)
                || lower.Contains($"@{wake}", StringComparison.Ordinal);
        }
    }
}

// Source: Domain/CallSession.cs
namespace IntoChat.Software.Calls.Domain
{
    internal enum CallAudience
    {
        SoloOwner,
        Group,
    }

    internal enum AssistantPresence
    {
        Answering,
        CaptionsOnly,
    }

    internal enum TurnAction
    {
        Capture,
        AnswerFromAudio,
        AnswerFromText,
    }

    internal sealed class CallSession(BrainId hostBrain)
    {
        private int _humans;
        private int _ownerPresent;

        public BrainId HostBrain { get; } = hostBrain;
        public BrainId OwnerBrain => HostBrain;
        public AssistantPresence Assistant { get; set; } = AssistantPresence.CaptionsOnly;
        public int Humans => Volatile.Read(ref _humans);
        public CallAudience Audience => Humans <= 1 ? CallAudience.SoloOwner : CallAudience.Group;
        public bool OwnerPresent => Volatile.Read(ref _ownerPresent) == 1;
        public bool IsSoloOwnerCall => Audience is CallAudience.SoloOwner && OwnerPresent;
        public bool Answers => Assistant is AssistantPresence.Answering && OwnerPresent;

        public void Seed(int humans, bool ownerPresent)
        {
            Volatile.Write(ref _humans, Math.Max(0, humans));
            Volatile.Write(ref _ownerPresent, ownerPresent ? 1 : 0);
        }

        public void Joined(string identity)
        {
            Interlocked.Increment(ref _humans);
            NoteOwner(identity, present: true);
        }

        public void Left(string identity)
        {
            while (true)
            {
                var current = Volatile.Read(ref _humans);
                if (current <= 0) { break; }
                if (Interlocked.CompareExchange(ref _humans, current - 1, current) == current) { break; }
            }

            NoteOwner(identity, present: false);
        }

        private void NoteOwner(string identity, bool present)
        {
            if (!string.Equals(identity, HostBrain.Value, StringComparison.Ordinal)) { return; }
            Volatile.Write(ref _ownerPresent, present ? 1 : 0);
        }
    }
}

// Source: Domain/CallTranscriptLedger.cs
namespace IntoChat.Software.Calls.Domain
{
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;

    internal static class CallTranscriptLedger
    {
        public static CallTranscriptLine[] Apply(
            IReadOnlyList<CallTranscriptLine> existing,
            IReadOnlyList<CallTranscriptLine> incoming,
            int maxLines)
        {
            ArgumentNullException.ThrowIfNull(existing);
            ArgumentNullException.ThrowIfNull(incoming);
            if (incoming.Count == 0) { return [.. existing]; }

            var lines = new List<CallTranscriptLine>(existing.Count + incoming.Count);
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            AddExisting(existing, lines, index);
            MergeIncoming(incoming, lines, index);

            var overflow = lines.Count - Math.Max(1, maxLines);
            if (overflow > 0) { lines.RemoveRange(0, overflow); }
            return [.. lines];
        }

        private static void AddExisting(
            IReadOnlyList<CallTranscriptLine> existing,
            List<CallTranscriptLine> lines,
            Dictionary<string, int> index)
        {
            foreach (var line in existing)
            {
                if (IsUsable(line) && index.TryAdd(line.TurnId, lines.Count))
                {
                    lines.Add(line);
                }
            }
        }

        private static void MergeIncoming(
            IReadOnlyList<CallTranscriptLine> incoming,
            List<CallTranscriptLine> lines,
            Dictionary<string, int> index)
        {
            foreach (var line in incoming)
            {
                if (!IsUsable(line)) { continue; }
                if (index.TryGetValue(line.TurnId, out var at))
                {
                    if (!lines[at].IsFinal || line.IsFinal)
                    {
                        lines[at] = line;
                    }
                    continue;
                }

                index[line.TurnId] = lines.Count;
                lines.Add(line);
            }
        }

        private static bool IsUsable(CallTranscriptLine line)
            => !string.IsNullOrWhiteSpace(line.TurnId) && !string.IsNullOrWhiteSpace(line.Text);
    }
}

// Source: Domain/CallTurnPolicy.cs
namespace IntoChat.Software.Calls.Domain
{
    internal static class CallTurnPolicy
    {
        public static TurnAction Decide(CallSession session, bool addressed, bool asked)
        {
            ArgumentNullException.ThrowIfNull(session);
            if (!session.Answers) { return TurnAction.Capture; }
            if (session.Audience is CallAudience.SoloOwner) { return TurnAction.AnswerFromAudio; }
            return addressed || asked ? TurnAction.AnswerFromText : TurnAction.Capture;
        }

        public static bool MayUseOwnerTools(CallSession session, string? speakerId)
        {
            ArgumentNullException.ThrowIfNull(session);
            return !string.IsNullOrWhiteSpace(speakerId)
                && string.Equals(speakerId, session.OwnerBrain.Value, StringComparison.Ordinal);
        }

        public static bool Addressed(string agentHandle, string? text)
            => CallRoomModel.MatchesWakeAddress(text, agentHandle);
    }
}

// Source: Domain/ConversationFloor.cs
namespace IntoChat.Software.Calls.Domain
{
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

        public long CurrentEpoch { get { lock (_gate) { return _epoch; } } }
        public FloorPhase Phase { get { lock (_gate) { return _phase; } } }
        public bool IsSpeaking { get { lock (_gate) { return _phase == FloorPhase.Speaking; } } }
        public bool IsAsking { get { lock (_gate) { return _pushToAskActive; } } }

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

        public bool TryAcceptOutboundAudio(long epoch, string? itemId, int pcm16ByteCount, int sampleRate, out bool becameSpeaking)
        {
            var chunkMs = sampleRate > 0 && pcm16ByteCount >= 2 ? pcm16ByteCount / 2.0 * 1000.0 / sampleRate : 0.0;
            lock (_gate)
            {
                if (epoch != _epoch) { becameSpeaking = false; return false; }
                becameSpeaking = _phase != FloorPhase.Speaking;
                if (becameSpeaking)
                {
                    _phase = FloorPhase.Speaking;
                    _speakingStartedTicks = _clock.GetTimestamp();
                    _queuedAudioMs = 0;
                }
                if (!string.IsNullOrWhiteSpace(itemId)) { _activeItemId = itemId; }
                _queuedAudioMs += chunkMs;
                return true;
            }
        }

        public void CompleteTurn(long epoch)
        {
            lock (_gate)
            {
                if (epoch != _epoch) { return; }
                _phase = FloorPhase.Listening;
                _activeItemId = null;
                _speakingStartedTicks = 0;
                _queuedAudioMs = 0;
            }
        }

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
                if (active) { _pushToAskLatched = true; }
                shouldInterrupt = active && _phase != FloorPhase.Listening;
            }

            interrupted = shouldInterrupt ? BargeIn() : null;
        }

        public bool TakeAskTurn()
        {
            lock (_gate)
            {
                if (_pushToAskActive)
                {
                    _pushToAskLatched = false;
                    return true;
                }

                if (!_pushToAskLatched) { return false; }
                _pushToAskLatched = false;
                return true;
            }
        }

        public static string TruncateInterruptedTranscript(string fullText, int playedAudioMs, int totalQueuedAudioMs)
        {
            if (string.IsNullOrWhiteSpace(fullText)) { return string.Empty; }

            var trimmed = fullText.Trim();
            if (totalQueuedAudioMs <= 0 || playedAudioMs >= totalQueuedAudioMs) { return trimmed; }
            if (playedAudioMs <= 80) { return string.Empty; }

            var ratio = Math.Clamp((double)playedAudioMs / totalQueuedAudioMs, 0.05, 1.0);
            var targetChars = Math.Max(1, (int)Math.Round(trimmed.Length * ratio));
            if (targetChars >= trimmed.Length) { return trimmed; }

            var cut = targetChars;
            while (cut > 0 && !char.IsWhiteSpace(trimmed[cut - 1]) && targetChars - cut < 12) { cut--; }

            var slice = (cut > 0 ? trimmed[..cut] : trimmed[..targetChars]).TrimEnd(' ', ',', ';', ':');
            return slice.Length == 0 ? string.Empty : $"{slice}—";
        }
    }
}

// Source: Domain/Pcm16Wav.cs
namespace IntoChat.Software.Calls.Domain
{
    using System.Buffers.Binary;

    internal static class Pcm16Wav
    {
        public static MemoryStream Wrap(byte[] pcm16Le, int sampleRate)
        {
            ArgumentNullException.ThrowIfNull(pcm16Le);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);

            const short channels = 1;
            const short bitsPerSample = 16;
            const short blockAlign = channels * (bitsPerSample / 8);
            var byteRate = sampleRate * channels * (bitsPerSample / 8);
            var wav = new byte[44 + pcm16Le.Length];

            "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + pcm16Le.Length);
            "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
            "fmt "u8.CopyTo(wav.AsSpan(12, 4));
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), channels);
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), byteRate);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), blockAlign);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), bitsPerSample);
            "data"u8.CopyTo(wav.AsSpan(36, 4));
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), pcm16Le.Length);
            pcm16Le.CopyTo(wav.AsSpan(44));

            return new MemoryStream(wav, writable: false);
        }

        public static MemoryStream SilentProbe(int sampleRate) => Wrap(new byte[sampleRate * 2], sampleRate);
    }
}

// Source: Domain/TranscriptSegment.cs
namespace IntoChat.Software.Calls.Domain
{
    internal sealed record TranscriptSegment(
        string SegmentId,
        string SpeakerId,
        string SpeakerName,
        string Text,
        bool IsFinal,
        DateTimeOffset At,
        string? TrackSid = null,
        string? SenderIdentity = null)
    {
        public string Sender => string.IsNullOrWhiteSpace(SenderIdentity) ? SpeakerId : SenderIdentity;
    }
}

// Source: Domain/VoiceLocalePolicy.cs
namespace IntoChat.Software.Calls.Domain
{
    using IntoChat.Sdk.Settings;
    using Microsoft.Extensions.Logging;

    internal readonly record struct VoiceLocalePolicy(string DisplayLanguage, string IsoCode)
    {
        public static readonly VoiceLocalePolicy DefaultEnglish = new("English", "en");

        public static VoiceLocalePolicy FromUserSetting(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) { return DefaultEnglish; }
            var trimmed = raw.Trim();
            var normalized = trimmed.ToLowerInvariant().Split(['-', '_'], 2)[0];
            return normalized switch
            {
                "en" or "english" => DefaultEnglish,
                "uk" or "ukrainian" or "українська" => new("Ukrainian", "uk"),
                "de" or "german" or "deutsch" => new("German", "de"),
                "es" or "spanish" or "español" or "espanol" => new("Spanish", "es"),
                "fr" or "french" or "français" or "francais" => new("French", "fr"),
                "pl" or "polish" or "polski" => new("Polish", "pl"),
                "fi" or "finnish" or "suomi" => new("Finnish", "fi"),
                "it" or "italian" or "italiano" => new("Italian", "it"),
                "pt" or "portuguese" or "português" or "portugues" => new("Portuguese", "pt"),
                "nl" or "dutch" or "nederlands" => new("Dutch", "nl"),
                "sv" or "swedish" or "svenska" => new("Swedish", "sv"),
                "no" or "nb" or "nn" or "norwegian" or "norsk" => new("Norwegian", "no"),
                "da" or "danish" or "dansk" => new("Danish", "da"),
                "cs" or "czech" or "čeština" or "cestina" => new("Czech", "cs"),
                "ja" or "japanese" or "日本語" => new("Japanese", "ja"),
                "ko" or "korean" or "한국어" => new("Korean", "ko"),
                "zh" or "chinese" or "中文" => new("Chinese", "zh"),
                _ when normalized.Length == 2 && char.IsLetter(normalized[0]) && char.IsLetter(normalized[1]) => new(trimmed, normalized),
                _ => DefaultEnglish,
            };
        }

        public static async Task<VoiceLocalePolicy> ResolveForBrainAsync(
            INeuronProxies neurons,
            BrainId hostBrain,
            ILogger? logger = null,
            CancellationToken ct = default)
        {
            if (hostBrain.IsSystem || string.IsNullOrWhiteSpace(hostBrain.Value)) { return DefaultEnglish; }

            try
            {
                var settings = await neurons
                    .Get<IUserSettings>(new NeuronId(hostBrain, "os.settings", IUserSettings.DefaultKey))
                    .Read()
                    .WaitAsync(ct)
                    .ConfigureAwait(false);
                return FromUserSetting(settings.Language);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogDebug(ex, "Could not read IUserSettings language for brain {BrainId}; defaulting to English.", hostBrain.Value);
                return DefaultEnglish;
            }
        }

        public string BuildSystemDirective()
            => $"LANGUAGE RULE: Your default spoken and understood language is {DisplayLanguage} ('{IsoCode}'). "
                + $"Always start and reply in {DisplayLanguage}. Never switch to Spanish, Finnish, or any other language "
                + "due to ambient noise, mic clicks, breaths, or short ambiguous sounds—only switch languages if the user clearly speaks a complete sentence in another language.";

        public string BuildInitialGreetingPrompt()
            => $"[Call connected. Greet the user briefly in {DisplayLanguage} in one short, natural sentence.]";
    }
}

// Source: Domain/VoiceReadiness.cs
namespace IntoChat.Software.Calls.Domain
{
    internal enum VoiceModePreference
    {
        Auto,
        CloudWebRtc,
        LocalPipeline,
        PeerRoom,
    }

    internal sealed record VoiceReadiness(
        bool CloudWebRtcReady,
        bool LocalTalkReady,
        bool DictationReady,
        string? CloudUnavailableReason,
        string? LocalUnavailableReason,
        bool DictationReachable = true,
        string? DictationError = null);

    internal sealed record CallLaunchPlan(
        string Kind,
        string? WebSocketUrl = null,
        string? RoomId = null,
        bool IncludeIno = true,
        string? UnavailableReason = null,
        bool VideoEnabled = false,
        string? HostBrain = null,
        string? ConversationBrain = null)
    {
        public static CallLaunchPlan ForWebSocketTalk(string wsUrl)
            => new("websocket_talk", WebSocketUrl: wsUrl);

        public static CallLaunchPlan ForPeerRoom(
            string roomId,
            bool includeIno,
            bool videoEnabled = false,
            string? hostBrain = null,
            string? conversationBrain = null)
            => new(
                "peer_room",
                RoomId: roomId,
                IncludeIno: includeIno,
                VideoEnabled: videoEnabled,
                HostBrain: hostBrain,
                ConversationBrain: conversationBrain);

        public static CallLaunchPlan Unavailable(string reason)
            => new("unavailable", UnavailableReason: reason);
    }
}
