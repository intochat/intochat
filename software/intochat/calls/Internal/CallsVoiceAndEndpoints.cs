// Refactored Calls voice pipeline (including PersonaPlexRealtimeClient) and Talk/Calls HTTP endpoints.

namespace IntoChat.Software.Calls.Infrastructure.Voice
{
    using IntoChat.Access;
    using IntoChat.Invocation;
    using IntoChat.Sdk.AI.Voice;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Orleans;
    using IntoChat.Software.Calls.Domain;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;
    using IntoChat.Sdk.AI.Agents;
    using IntoChat.Sdk.AI.Knowledge;
    using IntoChat.Sdk.AI.Models;
    using System.Text;
    using System.Threading.Channels;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Infrastructure;
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Software.Calls.Presentation;
    using IntoChat.Sdk.AI;
    using IntoChat.Sdk.AI.Devices.Voice;
    using System.Net.WebSockets;
    using System.Runtime.CompilerServices;
    using System.Text.Json;
    using System.Buffers.Binary;
    using IntoChat.Sdk.Secrets;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using OpenAI;
    using System.Text.Json.Serialization;
    using System.Buffers.Text;
    using System.Collections.Concurrent;
    using System.Diagnostics.CodeAnalysis;
    using System.Security.Cryptography;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using Concentus;
    using Concentus.Oggfile;
    using NAudio.Wave;
    using NLayer;
    using IntoChat.Sdk.Settings;

    internal sealed class CallRecord(TimeProvider? clock = null)
    {
        private const string AssistantId = "\u0001assistant";

        private readonly TimeProvider _clock = clock ?? TimeProvider.System;

        private readonly CallTranscript _transcript = new();
        private readonly List<string> _tools = [];
        private readonly HashSet<string> _humanParticipantIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lock _gate = new();
        private int _turnSequence;

        public long Started { get; set; }
        public int LineCount => _transcript.Count;

        public void Heard(string text) => HeardFrom("You", text);

        public void HeardFrom(string? speaker, string text, string? participantId = null, DateTimeOffset? at = null)
        {
            var resolvedSpeaker = string.IsNullOrWhiteSpace(speaker) ? "You" : speaker.Trim();
            if (!string.IsNullOrWhiteSpace(participantId))
            {
                lock (_gate) { _humanParticipantIds.Add(participantId.Trim()); }
            }

            _transcript.Append(
                string.IsNullOrWhiteSpace(participantId) ? resolvedSpeaker : participantId.Trim(),
                resolvedSpeaker,
                text,
                $"heard-{Interlocked.Increment(ref _turnSequence)}",
                at ?? _clock.GetUtcNow());
        }

        public void RecordParticipant(string? participantId)
        {
            if (string.IsNullOrWhiteSpace(participantId)) { return; }
            lock (_gate) { _humanParticipantIds.Add(participantId.Trim()); }
        }

        public void Replied(string? text, DateTimeOffset? at = null)
            => _transcript.Append(AssistantId, "Assistant", text, $"reply-{Interlocked.Increment(ref _turnSequence)}", at ?? _clock.GetUtcNow());

        public void UsedTools(IEnumerable<string> names)
        {
            lock (_gate)
            {
                foreach (var name in names)
                {
                    if (!string.IsNullOrWhiteSpace(name) && !_tools.Contains(name, StringComparer.Ordinal)) { _tools.Add(name); }
                }
            }
        }

        public CallSummaryDto? BuildSummary(
            string roomId, TimeSpan duration, DateTimeOffset endedAt, string assistantName = "Assistant", string mode = "voice")
        {
            var lines = _transcript.Snapshot();
            if (lines.Length == 0) { return null; }

            var durationSeconds = Math.Max(1, (int)Math.Round(duration.TotalSeconds));
            var startedAt = endedAt - TimeSpan.FromSeconds(durationSeconds);
            var transcript = lines.Select(line => new CallTranscriptLineDto(
                line.SpeakerId == AssistantId ? assistantName : line.SpeakerName,
                line.Text,
                line.At,
                line.SpeakerId == AssistantId ? null : line.SpeakerId)).ToArray();

            string[] participants;
            string[] tools;
            lock (_gate)
            {
                participants = transcript.Select(static l => l.Speaker).Concat(_humanParticipantIds).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                tools = [.. _tools];
            }

            return new CallSummaryDto(roomId, mode, durationSeconds, participants, tools, transcript, startedAt, endedAt);
        }

        public string? Summary(TimeSpan duration, string assistantName = "Assistant")
        {
            var lines = _transcript.Snapshot();
            if (lines.Length == 0) { return null; }

            string[] tools;
            lock (_gate) { tools = [.. _tools]; }

            var minutes = (int)duration.TotalMinutes;
            var length = minutes > 0 ? $"{minutes} min {duration.Seconds:00} s" : $"{Math.Max(1, duration.Seconds)} s";
            var text = new System.Text.StringBuilder();
            text.Append("Voice call · ").Append(length).AppendLine();
            if (tools.Length > 0) { text.Append("Used ").Append(string.Join(", ", tools)).AppendLine(); }
            text.AppendLine().Append("Transcript (").Append(lines.Length).Append(lines.Length == 1 ? " line)" : " lines)").AppendLine();
            foreach (var line in lines)
            {
                text.Append("- **").Append(line.SpeakerId == AssistantId ? assistantName : line.SpeakerName).Append("**: ").Append(line.Text).AppendLine();
            }
            return text.ToString().TrimEnd();
        }
    }

    internal sealed record CallTranscriptLine(
        string TurnId,
        string SpeakerId,
        string SpeakerName,
        string Text,
        DateTimeOffset At,
        bool IsFinal);

    internal sealed class CallTranscript
    {
        public const int MaxLines = 2_000;

        private readonly List<CallTranscriptLine> _lines = [];
        private readonly Dictionary<string, int> _indexByTurn = new(StringComparer.Ordinal);
        private readonly Lock _gate = new();

        public int Count { get { lock (_gate) { return _lines.Count; } } }

        public void Append(string? speakerId, string? speakerName, string? text, string? turnId, DateTimeOffset at, bool isFinal = true)
        {
            if (string.IsNullOrWhiteSpace(text)) { return; }

            var id = string.IsNullOrWhiteSpace(speakerId) ? "you" : speakerId.Trim();
            var name = string.IsNullOrWhiteSpace(speakerName) ? id : speakerName.Trim();
            var turn = string.IsNullOrWhiteSpace(turnId) ? $"turn-{Guid.NewGuid():N}" : turnId.Trim();
            var line = new CallTranscriptLine(turn, id, name, text.Trim(), at, isFinal);

            lock (_gate)
            {
                if (_indexByTurn.TryGetValue(turn, out var index))
                {
                    if (_lines[index].IsFinal && !isFinal) { return; }
                    _lines[index] = line;
                    return;
                }

                if (_lines.Count >= MaxLines) { return; }
                _indexByTurn[turn] = _lines.Count;
                _lines.Add(line);
            }
        }

        public CallTranscriptLine[] Snapshot() { lock (_gate) { return [.. _lines]; } }

        public string[] SpeakerIds()
        {
            lock (_gate)
            {
                return [.. _lines.Select(static l => l.SpeakerId).Where(static id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase)];
            }
        }
    }

    internal sealed class CascadedBrainResponder(
        string agentIdentity,
        string agentDisplayName,
        Func<Func<TalkTool, CancellationToken, Task>, CancellationToken, Task<IChatClient>> openChatAsync,
        ITextToSpeechClient speak,
        ICallAudioOutput audioOutput,
        ICallEventSink eventSink,
        ICallTranscriptWriter? transcripts = null,
        CallRecord? callRecord = null,
        TimeProvider? clock = null,
        string? voiceId = null,
        ILogger? logger = null) : IAsyncDisposable
    {
        internal const int OutputSampleRate = CascadedPcmPacer.OutputSampleRate;
        internal const int PcmChunkDurationMs = CascadedPcmPacer.PcmChunkDurationMs;
        internal const int PcmChunkBytes = CascadedPcmPacer.PcmChunkBytes;

        private readonly TimeProvider _clock = clock ?? TimeProvider.System;
        private readonly Lock _gate = new();
        private readonly List<ChatMessage> _standaloneHistory = [];

        private CancellationTokenSource? _activeTurnCts;
        private Task? _activeTurnTask;
        private int _turnCounter;
        private bool _speaking;
        private bool _disposed;

        public bool IsSpeaking { get { lock (_gate) { return _speaking; } } }

        public void Interrupt()
        {
            CancellationTokenSource? toCancel;
            lock (_gate) { toCancel = _activeTurnCts; _activeTurnCts = null; _speaking = false; }
            audioOutput.ClearQueue();
            CancelSafe(toCancel);
        }

        public void EnqueuePrompt(string prompt, CancellationToken sessionCt, string? instructions = null)
        {
            if (string.IsNullOrWhiteSpace(prompt) || Volatile.Read(ref _disposed)) { return; }

            CancellationTokenSource? priorCts;
            var turnCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
            lock (_gate)
            {
                priorCts = _activeTurnCts;
                _activeTurnCts = turnCts;
                _speaking = false;
                _activeTurnTask = Task.Run(() => RunTurnAsync(prompt.Trim(), instructions, turnCts, sessionCt), CancellationToken.None);
            }

            audioOutput.ClearQueue();
            CancelSafe(priorCts);
        }

        public async Task RespondAsync(string prompt, CancellationToken ct, string? instructions = null)
        {
            if (string.IsNullOrWhiteSpace(prompt) || Volatile.Read(ref _disposed)) { return; }

            CancellationTokenSource? priorCts;
            using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_gate) { priorCts = _activeTurnCts; _activeTurnCts = turnCts; _speaking = false; }

            audioOutput.ClearQueue();
            CancelSafe(priorCts);
            await RunTurnAsync(prompt.Trim(), instructions, turnCts, ct).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, true)) { return; }
            Task? pending;
            CancellationTokenSource? cts;
            lock (_gate) { cts = _activeTurnCts; _activeTurnCts = null; pending = _activeTurnTask; _activeTurnTask = null; _speaking = false; }

            audioOutput.ClearQueue();
            CancelSafe(cts);
            if (pending is not null)
            {
                try { await pending.ConfigureAwait(false); }
                catch (OperationCanceledException ex) { _ = ex; }
            }
        }

        private async Task RunTurnAsync(string prompt, string? instructions, CancellationTokenSource turnCts, CancellationToken sessionCt)
        {
            var ct = turnCts.Token;
            var replyTurnId = $"cascaded-{Interlocked.Increment(ref _turnCounter)}";
            try
            {
                await eventSink.PublishStateAsync("thinking", sessionCt).ConfigureAwait(false);
                var chat = await openChatAsync((tool, token) =>
                {
                    callRecord?.UsedTools([tool.Name]);
                    return eventSink.PublishToolAsync(tool.CallId, tool.Name, tool.Status, tool.Label, token);
                }, ct).ConfigureAwait(false);

                var finalText = await StreamChatAndTtsAsync(chat, BuildMessages(chat, prompt, instructions), replyTurnId, ct, sessionCt).ConfigureAwait(false);
                await FinalizeTurnAsync(chat, prompt, finalText, replyTurnId, turnCts, sessionCt).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException or System.ClientModel.ClientResultException)
            {
                logger?.LogWarning(ex, "Cascaded voice turn failed.");
                await eventSink.PublishErrorAsync(ex.Message, CancellationToken.None).ConfigureAwait(false);
                if (!sessionCt.IsCancellationRequested) { await eventSink.PublishStateAsync("listening", CancellationToken.None).ConfigureAwait(false); }
            }
            finally { ClearActiveTurnIfCurrent(turnCts); }
        }

        private async Task<string> StreamChatAndTtsAsync(
            IChatClient chat, List<ChatMessage> messages, string replyTurnId, CancellationToken ct, CancellationToken sessionCt)
        {
            var pending = new StringBuilder();
            var fullReply = new StringBuilder();
            var sentences = Channel.CreateBounded<string>(new BoundedChannelOptions(8) { SingleReader = true, SingleWriter = true });
            var ttsTask = Task.Run(() => ConsumeSentencesAsync(sentences.Reader, ct, sessionCt), ct);
            var emittedFirst = false;
            try
            {
                await foreach (var update in chat.GetStreamingResponseAsync(messages, null, ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(update.Text)) { continue; }
                    fullReply.Append(update.Text);
                    pending.Append(update.Text);
                    await WriteTranscriptSegmentAsync(replyTurnId, fullReply.ToString().Trim(), isFinal: false, ct).ConfigureAwait(false);
                    foreach (var s in SentenceChunker.Complete(pending, allowFirstClauseSplit: !emittedFirst)) { emittedFirst = true; await sentences.Writer.WriteAsync(s, ct).ConfigureAwait(false); }
                }
                var remainder = pending.ToString().Trim();
                if (remainder.Length > 0) { await sentences.Writer.WriteAsync(remainder, ct).ConfigureAwait(false); }
                sentences.Writer.TryComplete();
                await ttsTask.ConfigureAwait(false);
                return fullReply.ToString().Trim();
            }
            catch { sentences.Writer.TryComplete(); throw; }
        }

        private async Task ConsumeSentencesAsync(ChannelReader<string> reader, CancellationToken ct, CancellationToken sessionCt)
        {
            await foreach (var sentence in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await CascadedPcmPacer.SynthesizeAndPublishAsync(
                    sentence, voiceId, speak, audioOutput, _clock, () => MarkSpeakingAsync(sessionCt), ct).ConfigureAwait(false);
            }
        }

        private async Task MarkSpeakingAsync(CancellationToken sessionCt)
        {
            bool becameSpeaking;
            lock (_gate) { becameSpeaking = !_speaking; _speaking = true; }
            if (becameSpeaking) { await eventSink.PublishStateAsync("speaking", sessionCt).ConfigureAwait(false); }
        }

        private async Task FinalizeTurnAsync(
            IChatClient chat, string prompt, string finalText, string replyTurnId, CancellationTokenSource turnCts, CancellationToken sessionCt)
        {
            if (finalText.Length > 0)
            {
                callRecord?.Replied(finalText);
                if (chat is not ConversationChatClient)
                {
                    lock (_gate) { _standaloneHistory.Add(new ChatMessage(ChatRole.User, prompt)); _standaloneHistory.Add(new ChatMessage(ChatRole.Assistant, finalText)); }
                }
                await WriteTranscriptSegmentAsync(replyTurnId, finalText, isFinal: true, sessionCt).ConfigureAwait(false);
            }

            lock (_gate) { if (ReferenceEquals(_activeTurnCts, turnCts)) { _speaking = false; } }
            await eventSink.PublishStateAsync("listening", sessionCt).ConfigureAwait(false);
        }

        private Task WriteTranscriptSegmentAsync(string turnId, string text, bool isFinal, CancellationToken ct)
            => transcripts is null
                ? Task.CompletedTask
                : transcripts.WriteAsync(new TranscriptSegment(turnId, ICallTranscript.AssistantSpeakerId, agentDisplayName, text, isFinal, _clock.GetUtcNow(), SenderIdentity: agentIdentity), ct);

        private void ClearActiveTurnIfCurrent(CancellationTokenSource turnCts)
        {
            lock (_gate)
            {
                if (ReferenceEquals(_activeTurnCts, turnCts)) { _activeTurnCts = null; _speaking = false; }
            }
        }

        private List<ChatMessage> BuildMessages(IChatClient chat, string prompt, string? instructions)
        {
            if (chat is ConversationChatClient) { return [new ChatMessage(ChatRole.User, prompt)]; }
            lock (_gate)
            {
                var list = new List<ChatMessage>(_standaloneHistory.Count + 2);
                if (!string.IsNullOrWhiteSpace(instructions)) { list.Add(new ChatMessage(ChatRole.System, instructions)); }
                list.AddRange(_standaloneHistory);
                list.Add(new ChatMessage(ChatRole.User, prompt));
                return list;
            }
        }

        private static void CancelSafe(CancellationTokenSource? cts)
        {
            if (cts is null) { return; }
            try { cts.Cancel(); }
            catch (ObjectDisposedException ex) { _ = ex; }
        }
    }

    internal static class CascadedPcmPacer
    {
        internal const int OutputSampleRate = 24_000;
        internal const int PcmChunkDurationMs = 20;
        internal const int PcmChunkBytes = OutputSampleRate * 2 * PcmChunkDurationMs / 1000;
        private static readonly TimeSpan PcmChunkDuration = TimeSpan.FromMilliseconds(PcmChunkDurationMs);
        private const int PrebufferChunkCount = 2;

        public static async Task SynthesizeAndPublishAsync(
            string sentence,
            string? voiceId,
            ITextToSpeechClient speak,
            ICallAudioOutput audioOutput,
            TimeProvider clock,
            Func<Task> onFirstAudioAsync,
            CancellationToken turnCt)
        {
            turnCt.ThrowIfCancellationRequested();
            var ttsOptions = string.IsNullOrWhiteSpace(voiceId) ? null : new TextToSpeechOptions { VoiceId = voiceId };
            var response = await speak.GetAudioAsync(sentence, ttsOptions, turnCt).ConfigureAwait(false);
            turnCt.ThrowIfCancellationRequested();

            var data = response.Contents.OfType<DataContent>().FirstOrDefault(static c => !c.Data.IsEmpty);
            if (data is null) { return; }

            var pcm = VoiceAudioDecoder.DecodeToMonoPcm16(data, OutputSampleRate);
            if (pcm.Length < 2) { return; }

            await onFirstAudioAsync().ConfigureAwait(false);
            await PublishChunksAsync(pcm, audioOutput, clock, turnCt).ConfigureAwait(false);
        }

        private static async Task PublishChunksAsync(
            byte[] pcm, ICallAudioOutput audioOutput, TimeProvider clock, CancellationToken turnCt)
        {
            var chunkIndex = 0;
            for (var offset = 0; offset < pcm.Length; offset += PcmChunkBytes)
            {
                turnCt.ThrowIfCancellationRequested();
                var chunkLen = Math.Min(PcmChunkBytes, pcm.Length - offset) & ~1;
                if (chunkLen <= 0) { break; }

                var chunk = new byte[chunkLen];
                Buffer.BlockCopy(pcm, offset, chunk, 0, chunkLen);
                var chunkStart = clock.GetTimestamp();
                await audioOutput.PublishPcmAsync(chunk, turnCt).ConfigureAwait(false);

                if (offset + chunkLen < pcm.Length && chunkIndex >= PrebufferChunkCount)
                {
                    var remaining = PcmChunkDuration - clock.GetElapsedTime(chunkStart);
                    if (remaining > TimeSpan.Zero) { await Task.Delay(remaining, clock, turnCt).ConfigureAwait(false); }
                }

                chunkIndex++;
            }
        }
    }

    internal readonly record struct ChatThreadHandle(INeuronProxies? Proxies, NeuronId Id)
    {
        public string ThreadKey => Id.Key;

        public static ChatThreadHandle For(INeuronProxies? proxies, BrainId brain, ConversationId conversation)
            => new(proxies, new NeuronId(brain, ChatDefaults.ThreadNeuronType, conversation.Value));

        public static ChatThreadHandle For(INeuronProxies? proxies, BrainId brain, string threadKey)
            => new(proxies, new NeuronId(brain, ChatDefaults.ThreadNeuronType, threadKey));

        private IAgentTurnSink? TryProxy()
            => Proxies?.Get<IAgentTurnSink>(Id);

        public Task<object?> ReadAsync(long? since = null, CancellationToken ct = default)
        {
            _ = since;
            _ = ct;
            return Task.FromResult<object?>(null);
        }

        public async Task<string?> SayAsync(string text, string? messageId = null, CancellationToken ct = default)
        {
            _ = messageId;
            if (TryProxy() is not { } proxy) { return null; }
            var replyId = await proxy.BeginReplyAsync("user", ct: ct).ConfigureAwait(false);
            await proxy.StreamDeltaAsync(replyId, text, ct).ConfigureAwait(false);
            await proxy.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
            return replyId;
        }

        public Task StopAsync(CancellationToken ct = default)
        {
            _ = ct;
            return Task.CompletedTask;
        }

        public async Task VoicedAsync(string heard, string reply, ModelId model, string exchangeId, CancellationToken ct = default)
        {
            _ = heard;
            _ = model;
            _ = exchangeId;
            if (TryProxy() is not { } proxy) { return; }
            if (!string.IsNullOrWhiteSpace(reply))
            {
                var replyId = await proxy.BeginReplyAsync("ino", ct: ct).ConfigureAwait(false);
                await proxy.StreamDeltaAsync(replyId, reply, ct).ConfigureAwait(false);
                await proxy.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
            }
        }

        public async Task PostCallSummaryAsync(CallSummaryDto summary, string postId, CancellationToken ct = default)
        {
            _ = postId;
            if (TryProxy() is not { } proxy) { return; }
            var replyId = await proxy.BeginReplyAsync("calls", ct: ct).ConfigureAwait(false);
            await proxy.StreamDeltaAsync(replyId, $"Call ended ({summary.DurationSeconds}s).", ct).ConfigureAwait(false);
            await proxy.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
        }

        public Task NotifyCallActivityAsync(string roomId, bool active, bool videoEnabled, string? hostBrain = null, CancellationToken ct = default)
        {
            _ = roomId;
            _ = active;
            _ = videoEnabled;
            _ = hostBrain;
            _ = ct;
            return Task.CompletedTask;
        }

        public Task ConfigureAsync(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null, CancellationToken ct = default)
        {
            _ = posture;
            _ = kind;
            _ = title;
            _ = leadAgentId;
            _ = ct;
            return Task.CompletedTask;
        }

        public async Task PostNoteAsync(string text, string postId, CancellationToken ct = default)
        {
            _ = postId;
            if (TryProxy() is not { } proxy) { return; }
            var replyId = await proxy.BeginReplyAsync("calls", ct: ct).ConfigureAwait(false);
            await proxy.StreamDeltaAsync(replyId, text, ct).ConfigureAwait(false);
            await proxy.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
        }

        public async Task PostReplyAsync(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default)
        {
            if (TryProxy() is not { } proxy) { return; }
            var replyId = await proxy.BeginReplyAsync(agentHandle, ct: ct).ConfigureAwait(false);
            await proxy.StreamDeltaAsync(replyId, text, ct).ConfigureAwait(false);
            await proxy.CompleteReplyAsync(replyId, cards, ct: ct).ConfigureAwait(false);
        }
    }

    internal static class VoiceRealtimeMessageTypes
    {
        public static readonly RealtimeServerMessageType Interrupted = new("interrupted");
        public static readonly RealtimeServerMessageType ToolEvent = new("tool");
    }

    internal interface IVoiceClients
    {
        Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct);
        Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct);
        Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct);
    }

    internal sealed class CallsOpenAiAudioHttpClient(HttpClient http)
    {
        public HttpClient Http { get; } = http;
    }

    internal sealed record Voice<T>(T? Client, ModelId? Model, string? Unavailable, bool OwnsClient = false) where T : class;

    internal sealed record CascadedVoicePipeline(
        ISpeechToTextClient Hear,
        ITextToSpeechClient Speak,
        IVoiceActivityDetector Vad,
        Func<Func<TalkTool, CancellationToken, Task>, CancellationToken, Task<IChatClient>> OpenChatAsync,
        bool OwnsHear = false,
        bool OwnsSpeak = false) : IDisposable
    {
        public void Dispose()
        {
            if (OwnsHear) { Hear.Dispose(); }
            if (OwnsSpeak) { Speak.Dispose(); }
        }
    }

    internal sealed record TalkVoice(
        IRealtimeClient? Client,
        ModelId? Model,
        bool RecordsItself,
        int InputRate,
        string? Unavailable,
        CascadedVoicePipeline? Cascaded = null)
    {
        public bool IsReady => Client is not null || Cascaded is not null;
    }

    internal sealed class PersonaPlexRealtimeClient(Uri voiceWsEndpoint) : IRealtimeClient
    {
        internal const int SampleRateHz = 24_000;
        private const string DefaultPersonaPlexVoice = "NATF2.pt";

        private readonly Uri _voiceWsEndpoint = voiceWsEndpoint ?? throw new ArgumentNullException(nameof(voiceWsEndpoint));

        public async Task<IRealtimeClientSession> CreateSessionAsync(
            RealtimeSessionOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var session = new PersonaPlexRealtimeSession(_voiceWsEndpoint, options);
            await session.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return session;
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }

        internal static Uri BuildConnectionUri(Uri baseEndpoint, RealtimeSessionOptions? options)
        {
            var rawVoice = options?.Voice?.Trim();
            var voice = !string.IsNullOrWhiteSpace(rawVoice) && rawVoice.EndsWith(".pt", StringComparison.OrdinalIgnoreCase)
                ? rawVoice
                : DefaultPersonaPlexVoice;
            var prompt = string.IsNullOrWhiteSpace(options?.Instructions)
                ? "You are Ino, the user's personal AI assistant in IntoChat. Respond naturally and concisely in live voice."
                : options.Instructions.Trim();

            var builder = new UriBuilder(baseEndpoint)
            {
                Query = $"voice={Uri.EscapeDataString(voice)}&prompt={Uri.EscapeDataString(prompt)}&input_rate={SampleRateHz}&output_rate={SampleRateHz}",
            };
            return builder.Uri;
        }

        private sealed class PersonaPlexRealtimeSession(Uri baseEndpoint, RealtimeSessionOptions? options) : IRealtimeClientSession
        {
            private readonly ClientWebSocket _ws = new();
            private readonly SemaphoreSlim _sendLock = new(1, 1);

            public RealtimeSessionOptions? Options { get; } = options;

            public async Task ConnectAsync(CancellationToken ct)
            {
                var target = BuildConnectionUri(baseEndpoint, Options);
                await _ws.ConnectAsync(target, ct).ConfigureAwait(false);
            }

            public async Task SendAsync(RealtimeClientMessage message, CancellationToken cancellationToken = default)
            {
                ArgumentNullException.ThrowIfNull(message);
                if (_ws.State != WebSocketState.Open)
                {
                    return;
                }

                if (message is InputAudioBufferAppendRealtimeClientMessage audio && audio.Content.Data.Length >= 2)
                {
                    await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        if (_ws.State == WebSocketState.Open)
                        {
                            await _ws.SendAsync(audio.Content.Data, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        _sendLock.Release();
                    }
                }
            }

            public async IAsyncEnumerable<RealtimeServerMessage> GetStreamingResponseAsync(
                [EnumeratorCancellation] CancellationToken cancellationToken = default)
            {
                var buffer = new byte[64 * 1024];
                using var frameBuffer = new MemoryStream();

                while (_ws.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
                {
                    frameBuffer.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await _ws.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            yield break;
                        }

                        frameBuffer.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    if (frameBuffer.Length == 0)
                    {
                        continue;
                    }

                    if (result.MessageType == WebSocketMessageType.Binary)
                    {
                        var pcmBytes = frameBuffer.ToArray();
                        yield return new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputAudioDelta)
                        {
                            Audio = Convert.ToBase64String(pcmBytes),
                        };
                        continue;
                    }

                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        var json = Encoding.UTF8.GetString(frameBuffer.GetBuffer(), 0, (int)frameBuffer.Length);
                        if (TryParseControlMessage(json) is { } serverMessage)
                        {
                            yield return serverMessage;
                        }
                    }
                }
            }

            public object? GetService(Type serviceType, object? serviceKey = null)
                => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

            public async ValueTask DisposeAsync()
            {
                try
                {
                    if (_ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    {
                        using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                        await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "session closed", closeCts.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException)
                {
                }
                finally
                {
                    _ws.Dispose();
                    _sendLock.Dispose();
                }
            }

            private static RealtimeServerMessage? TryParseControlMessage(string json)
            {
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object
                        || !doc.RootElement.TryGetProperty("type", out var typeProp)
                        || typeProp.ValueKind != JsonValueKind.String)
                    {
                        return null;
                    }

                    var kind = typeProp.GetString();
                    if (string.Equals(kind, "ready", StringComparison.OrdinalIgnoreCase))
                    {
                        return new ResponseCreatedRealtimeServerMessage(RealtimeServerMessageType.ResponseDone);
                    }

                    if (string.Equals(kind, "text", StringComparison.OrdinalIgnoreCase)
                        && doc.RootElement.TryGetProperty("text", out var textProp)
                        && textProp.ValueKind == JsonValueKind.String)
                    {
                        var text = textProp.GetString();
                        if (!string.IsNullOrEmpty(text))
                        {
                            return new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputTextDelta)
                            {
                                Text = text,
                            };
                        }
                    }

                    if (string.Equals(kind, "error", StringComparison.OrdinalIgnoreCase))
                    {
                        var msg = doc.RootElement.TryGetProperty("message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String
                            ? msgProp.GetString()
                            : "PersonaPlex voice session error.";
                        return new ErrorRealtimeServerMessage
                        {
                            Error = new ErrorContent(msg ?? "PersonaPlex voice session error."),
                        };
                    }
                }
                catch (JsonException)
                {
                }

                return null;
            }
        }
    }

    internal sealed class EnergyVoiceActivityDetector(float speechThreshold = 0.018f, int endSilenceMs = 280) : IVoiceActivityDetector
    {
        public bool Ready => true;

        public IVoiceActivity Open(int sampleRate = 16_000)
            => new EnergySession(Math.Max(8_000, sampleRate), speechThreshold, endSilenceMs);

        private sealed class EnergySession(int sampleRate, float threshold, int silenceMs) : IVoiceActivity
        {
            private readonly MemoryStream _utterance = new();
            private bool _speaking;
            private TimeSpan _speakingFor;
            private TimeSpan _silenceFor;

            public VoiceActivity Push(ReadOnlySpan<byte> pcm16)
            {
                if (pcm16.Length < 2) { return new VoiceActivity(_speaking, _speakingFor, []); }
                var sampleCount = pcm16.Length / 2;
                var frameDuration = TimeSpan.FromSeconds((double)sampleCount / sampleRate);
                double sumSq = 0;
                for (var i = 0; i < sampleCount; i++)
                {
                    var s = BinaryPrimitives.ReadInt16LittleEndian(pcm16.Slice(i * 2, 2)) / 32768.0;
                    sumSq += s * s;
                }

                var isSpeech = Math.Sqrt(sumSq / sampleCount) >= threshold;
                var ended = new List<ReadOnlyMemory<byte>>();
                if (isSpeech)
                {
                    if (!_speaking)
                    {
                        _speaking = true;
                        _speakingFor = TimeSpan.Zero;
                        _silenceFor = TimeSpan.Zero;
                        _utterance.SetLength(0);
                    }

                    _speakingFor += frameDuration;
                    _silenceFor = TimeSpan.Zero;
                    _utterance.Write(pcm16);
                }
                else if (_speaking)
                {
                    _utterance.Write(pcm16);
                    _silenceFor += frameDuration;
                    if (_silenceFor.TotalMilliseconds >= silenceMs)
                    {
                        ended.Add(_utterance.ToArray());
                        _utterance.SetLength(0);
                        _speaking = false;
                        _speakingFor = TimeSpan.Zero;
                        _silenceFor = TimeSpan.Zero;
                    }
                }

                return new VoiceActivity(_speaking, _speakingFor, [.. ended]);
            }

            public void Dispose() => _utterance.Dispose();
        }
    }

    internal sealed class SdkVoiceClients(
        ISpeechToTextClient? stt = null,
        ITextToSpeechClient? tts = null,
        IVoiceActivityDetector? vad = null,
        [FromKeyedServices("intochat.assistant")] IChatClient? assistantChat = null,
        IConfiguration? configuration = null,
        ISecretVaultPort? secretVault = null,
        ICredentialResolver? credentials = null,
        ILogger<SdkVoiceClients>? logger = null,
        CallsOpenAiAudioHttpClient? openAiAudioHttp = null,
        ISecretStatus? secretStatus = null,
        INeuronProxies? neuronProxies = null) : IVoiceClients
    {
        private const string VoiceDirective =
            "You are Assistant in a live voice call. Reply in concise, natural spoken sentences (1 to 3 sentences unless asked for detail). Avoid markdown tables or code blocks unless requested.";
        private const string LocalOnlyUnavailableMessage =
            "Local Only mode is active — download local Voice Models in Settings -> Voice & Calls or switch Intelligence Mode.";

        public async Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
        {
            if (IsLocalClientLoaded(stt))
            {
                return new Voice<ISpeechToTextClient>(stt, new ModelId("moonshine-tiny"), null, OwnsClient: false);
            }

            if (await IsLocalOnlyAsync(brain, ct).ConfigureAwait(false))
            {
                return new Voice<ISpeechToTextClient>(null, null, LocalOnlyUnavailableMessage);
            }

            if (await IsOpenAiConfiguredAsync(brain, ct).ConfigureAwait(false))
            {
                var model = configuration?["IntoChatOS:Software:intochat:calls:OpenAiSttModel"]?.Trim();
                if (string.IsNullOrWhiteSpace(model)) { model = "gpt-4o-mini-transcribe"; }
                var client = CreateOpenAiSttClient(model, await TryResolveFallbackKeyIfNoHttpAsync(brain, ct).ConfigureAwait(false));
                if (client is not null)
                {
                    return new Voice<ISpeechToTextClient>(client, new ModelId(model), null, OwnsClient: true);
                }
            }

            return new Voice<ISpeechToTextClient>(
                null,
                null,
                "No speech-to-text model is ready. Add an OpenAI API key in Settings -> AI & Providers or download local Voice Models in Settings -> Voice & Calls.");
        }

        public async Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
        {
            if (IsLocalClientLoaded(tts))
            {
                return new Voice<ITextToSpeechClient>(tts, new ModelId("kokoro-82m"), null, OwnsClient: false);
            }

            if (await IsLocalOnlyAsync(brain, ct).ConfigureAwait(false))
            {
                return new Voice<ITextToSpeechClient>(null, null, LocalOnlyUnavailableMessage);
            }

            if (await IsOpenAiConfiguredAsync(brain, ct).ConfigureAwait(false))
            {
                var model = configuration?["IntoChatOS:Software:intochat:calls:OpenAiTtsModel"]?.Trim();
                if (string.IsNullOrWhiteSpace(model)) { model = "gpt-4o-mini-tts"; }
                var client = CreateOpenAiTtsClient(model, await TryResolveFallbackKeyIfNoHttpAsync(brain, ct).ConfigureAwait(false));
                if (client is not null)
                {
                    return new Voice<ITextToSpeechClient>(client, new ModelId(model), null, OwnsClient: true);
                }
            }

            return new Voice<ITextToSpeechClient>(
                null,
                null,
                "No text-to-speech model is ready. Add an OpenAI API key in Settings -> AI & Providers or download local Voice Models in Settings -> Voice & Calls.");
        }

        public async Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
        {
            var router = await ReadRouterSnapshotSafeAsync(brain, ct).ConfigureAwait(false);
            var localOnly = RoutingProfiles.Parse(router?.RoutingProfile) == RoutingProfile.LocalOnly;

            var personaPlexUri = ResolvePersonaPlexWsUri(router);
            if (personaPlexUri is not null)
            {
                return new TalkVoice(
                    new PersonaPlexRealtimeClient(personaPlexUri),
                    new ModelId("nvidia/personaplex-7b-v1"),
                    RecordsItself: false,
                    InputRate: PersonaPlexRealtimeClient.SampleRateHz,
                    Unavailable: null);
            }

            var localHearReady = IsLocalClientLoaded(stt);
            var localSpeakReady = IsLocalClientLoaded(tts);

            if (!localOnly && (!localHearReady || !localSpeakReady))
            {
                var openAiKey = await TryResolveOpenAiKeyAsync(brain, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(openAiKey))
                {
                    var realtimeModel = configuration?["IntoChatOS:Software:intochat:calls:OpenAiRealtimeModel"]?.Trim();
                    if (string.IsNullOrWhiteSpace(realtimeModel)) { realtimeModel = "gpt-4o-realtime-preview"; }
                    try
                    {
                        IRealtimeClient rtClient = new OpenAIRealtimeClient(openAiKey, realtimeModel);
                        return new TalkVoice(rtClient, new ModelId(realtimeModel), RecordsItself: false, InputRate: 24_000, Unavailable: null);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger?.LogWarning(ex, "OpenAIRealtimeClient initialization failed; falling back to cascaded voice pipeline.");
                    }
                }
            }

            var hear = await Hear(brain, ct).ConfigureAwait(false);
            if (hear.Client is null)
            {
                return new TalkVoice(null, null, true, 16_000, hear.Unavailable);
            }

            var speak = await Speak(brain, ct).ConfigureAwait(false);
            if (speak.Client is null)
            {
                if (hear.OwnsClient) { hear.Client.Dispose(); }
                return new TalkVoice(null, null, true, 16_000, speak.Unavailable);
            }

            if (assistantChat is null)
            {
                if (hear.OwnsClient) { hear.Client.Dispose(); }
                if (speak.OwnsClient) { speak.Client.Dispose(); }
                return new TalkVoice(null, null, true, 16_000, "Assistant chat runtime is not registered for voice turns.");
            }

            var activeVad = vad is { Ready: true } ? vad : new EnergyVoiceActivityDetector();
            var cascaded = new CascadedVoicePipeline(
                hear.Client,
                speak.Client,
                activeVad,
                (_, _) => Task.FromResult<IChatClient>(new VoiceScopedChatClient(assistantChat, conversation.Value, VoiceDirective)),
                OwnsHear: hear.OwnsClient,
                OwnsSpeak: speak.OwnsClient);
            return new TalkVoice(null, hear.Model, RecordsItself: true, InputRate: 16_000, Unavailable: null, Cascaded: cascaded);
        }

        private static bool IsLocalClientLoaded(ISpeechToTextClient? client)
            => client is not null
                && (client.GetService(typeof(VoiceClientReadiness)) is not VoiceClientReadiness readiness || readiness.IsLoaded);

        private static bool IsLocalClientLoaded(ITextToSpeechClient? client)
            => client is not null
                && (client.GetService(typeof(VoiceClientReadiness)) is not VoiceClientReadiness readiness || readiness.IsLoaded);

        private ISpeechToTextClient? CreateOpenAiSttClient(string model, string? fallbackKey)
        {
            if (openAiAudioHttp is not null)
            {
                var opts = new OpenAIClientOptions
                {
                    Endpoint = openAiAudioHttp.Http.BaseAddress ?? new Uri("https://api.openai.com/v1/"),
                    Transport = new System.ClientModel.Primitives.HttpClientPipelineTransport(openAiAudioHttp.Http),
                };
                return new OpenAIClient(new System.ClientModel.ApiKeyCredential("egress-bound"), opts)
                    .GetAudioClient(model)
                    .AsISpeechToTextClient();
            }

            return string.IsNullOrWhiteSpace(fallbackKey)
                ? null
                : new OpenAIClient(fallbackKey).GetAudioClient(model).AsISpeechToTextClient();
        }

        private ITextToSpeechClient? CreateOpenAiTtsClient(string model, string? fallbackKey)
        {
            if (openAiAudioHttp is not null)
            {
                var opts = new OpenAIClientOptions
                {
                    Endpoint = openAiAudioHttp.Http.BaseAddress ?? new Uri("https://api.openai.com/v1/"),
                    Transport = new System.ClientModel.Primitives.HttpClientPipelineTransport(openAiAudioHttp.Http),
                };
                return new OpenAIClient(new System.ClientModel.ApiKeyCredential("egress-bound"), opts)
                    .GetAudioClient(model)
                    .AsITextToSpeechClient();
            }

            return string.IsNullOrWhiteSpace(fallbackKey)
                ? null
                : new OpenAIClient(fallbackKey).GetAudioClient(model).AsITextToSpeechClient();
        }

        private Uri? ResolvePersonaPlexWsUri(ProviderRouterSnapshotDto? router)
        {
            var configured = configuration?["IntoChatOS:Software:intochat:calls:PersonaPlexEndpoint"]?.Trim();
            if (!string.IsNullOrWhiteSpace(configured) && Uri.TryCreate(configured, UriKind.Absolute, out var cfgUri))
            {
                return SparkClusterStore.DeriveVoiceWsUri(cfgUri);
            }

            if (!string.IsNullOrWhiteSpace(router?.VoiceWsUrl) && Uri.TryCreate(router.VoiceWsUrl, UriKind.Absolute, out var routerWs))
            {
                return routerWs;
            }

            if (neuronProxies is not null)
            {
                return SparkClusterStore.TryResolveVoiceWsUri();
            }

            return null;
        }

        private async Task<ProviderRouterSnapshotDto?> ReadRouterSnapshotSafeAsync(string brain, CancellationToken ct)
        {
            if (neuronProxies is null)
            {
                return null;
            }

            try
            {
                var bid = BrainId.IsValid(brain) ? new BrainId(brain) : new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
                return await neuronProxies
                    .Get<IModelRegistry>(new NeuronId(bid, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .ReadRouterAsync(ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogDebug(ex, "ModelRegistry router lookup failed for voice.");
                return null;
            }
        }

        private async Task<bool> IsLocalOnlyAsync(string brain, CancellationToken ct)
            => RoutingProfiles.Parse((await ReadRouterSnapshotSafeAsync(brain, ct).ConfigureAwait(false))?.RoutingProfile) == RoutingProfile.LocalOnly;

        private async Task<bool> IsOpenAiConfiguredAsync(string brain, CancellationToken ct)
        {
            if (secretStatus is not null)
            {
                try
                {
                    var bid = BrainId.IsValid(brain) ? new BrainId(brain) : new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
                    if (await secretStatus.IsConfiguredAsync(bid, "provider.openai.api_key", ct).ConfigureAwait(false))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger?.LogDebug(ex, "Secret status check for provider.openai.api_key failed.");
                }
            }

            return !string.IsNullOrWhiteSpace(await TryResolveOpenAiKeyAsync(brain, ct).ConfigureAwait(false));
        }

        private Task<string?> TryResolveFallbackKeyIfNoHttpAsync(string brain, CancellationToken ct)
            => openAiAudioHttp is not null ? Task.FromResult<string?>(null) : TryResolveOpenAiKeyAsync(brain, ct);

        private async Task<string?> TryResolveOpenAiKeyAsync(string brain, CancellationToken ct)
        {
            if (credentials is not null)
            {
                try
                {
                    BrainId? bid = BrainId.IsValid(brain) ? new BrainId(brain) : null;
                    var resolved = await credentials.ResolveAsync(bid, AiProvider.OpenAI, ct).ConfigureAwait(false);
                    if (resolved.IsConfigured) { return resolved.ApiKey!.Trim(); }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger?.LogDebug(ex, "Credential resolver check for OpenAI failed.");
                }
            }

            if (secretVault is not null)
            {
                try
                {
                    var found = await secretVault.Named("provider.openai.api_key", ct).ConfigureAwait(false);
                    if (found.Status == SecretVaultStatus.Ok && found.Secret is { } secretRef)
                    {
                        var val = await secretVault.Resolve(secretRef, ct).ConfigureAwait(false);
                        if (val.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(val.Value))
                        {
                            return val.Value.Trim();
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger?.LogDebug(ex, "Secret vault lookup for provider.openai.api_key failed.");
                }
            }

            return null;
        }

        private sealed class VoiceScopedChatClient(IChatClient inner, string conversationId, string instructions)
            : DelegatingChatClient(inner)
        {
            public override Task<ChatResponse> GetResponseAsync(
                IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
                => base.GetResponseAsync(messages, MergeOptions(options), cancellationToken);

            public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
                IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
                => base.GetStreamingResponseAsync(messages, MergeOptions(options), cancellationToken);

            protected override void Dispose(bool disposing)
            {
                // Do not dispose shared DI assistant chat client.
            }

            private ChatOptions MergeOptions(ChatOptions? options)
            {
                var merged = options?.Clone() ?? new ChatOptions();
                if (string.IsNullOrWhiteSpace(merged.ConversationId)) { merged.ConversationId = $"calls:{conversationId}"; }
                if (string.IsNullOrWhiteSpace(merged.Instructions)) { merged.Instructions = instructions; }
                return merged;
            }
        }
    }

    internal static class SentenceChunker
    {
        private const int MinFirstClauseChars = 36;

        public static IEnumerable<string> Complete(StringBuilder pending, bool allowFirstClauseSplit = false)
        {
            ArgumentNullException.ThrowIfNull(pending);
            if (pending.Length == 0) { return []; }

            var text = pending.ToString();
            var results = new List<string>();
            var start = 0;
            var i = 0;
            var emittedAny = false;

            while (i < text.Length)
            {
                if (TryConsumeBreak(text, ref i, ref start, allowFirstClauseSplit, ref emittedAny, results))
                {
                    continue;
                }

                i++;
            }

            if (start > 0) { pending.Remove(0, start); }
            return results;
        }

        private static bool TryConsumeBreak(
            string text, ref int i, ref int start, bool allowFirstClauseSplit, ref bool emittedAny, List<string> results)
        {
            var c = text[i];
            if (c == '\n') { EmitSpan(text, start, i, i + 1, ref i, ref start, ref emittedAny, results); return true; }

            if (c is '.' or '!' or '?')
            {
                if (c == '.' && i > 0 && i + 1 < text.Length && char.IsDigit(text[i - 1]) && char.IsDigit(text[i + 1]))
                {
                    i++;
                    return true;
                }

                var end = i + 1;
                while (end < text.Length && text[end] is '.' or '!' or '?' or '"' or '\'' or ')' or ']') { end++; }
                EmitSpan(text, start, end, end, ref i, ref start, ref emittedAny, results);
                return true;
            }

            if (allowFirstClauseSplit && !emittedAny && (i - start) >= MinFirstClauseChars
                && c is ',' or ';' or ':' or '—' && i + 1 < text.Length && char.IsWhiteSpace(text[i + 1]))
            {
                EmitSpan(text, start, i + 1, i + 1, ref i, ref start, ref emittedAny, results);
                return true;
            }

            return false;
        }

        private static void EmitSpan(
            string text, int sliceStart, int sliceEnd, int scanFrom, ref int i, ref int start, ref bool emittedAny, List<string> results)
        {
            var piece = text[sliceStart..sliceEnd].Trim();
            if (piece.Length > 0) { results.Add(piece); emittedAny = true; }
            i = scanFrom;
            while (i < text.Length && char.IsWhiteSpace(text[i])) { i++; }
            start = i;
        }
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(TalkState), "state")]
    [JsonDerivedType(typeof(TalkHeard), "heard")]
    [JsonDerivedType(typeof(TalkReply), "reply")]
    [JsonDerivedType(typeof(TalkCancel), "cancel")]
    [JsonDerivedType(typeof(TalkTool), "tool")]
    [JsonDerivedType(typeof(TalkError), "error")]
    [JsonDerivedType(typeof(TalkInterrupt), "interrupt")]
    [JsonDerivedType(typeof(TalkBargeInAck), "barge_in_ack")]
    [JsonDerivedType(typeof(TalkEnd), "end")]
    internal abstract record TalkEvent;

    internal sealed record TalkState(string State) : TalkEvent;
    internal sealed record TalkHeard(string Text) : TalkEvent;
    internal sealed record TalkReply(string Text) : TalkEvent;
    internal sealed record TalkCancel : TalkEvent;
    internal sealed record TalkTool(string CallId, string Name, string Status, string? Label = null) : TalkEvent;
    internal sealed record TalkError(string Message) : TalkEvent;
    internal sealed record TalkInterrupt : TalkEvent;
    internal sealed record TalkBargeInAck : TalkEvent;
    internal sealed record TalkEnd : TalkEvent;

    internal sealed record SpeechRequest(string Text, string? Voice = null);
    internal sealed record TranscriptionResponse(string Text, string Model);
    internal sealed record TalkTicketRequest(string Conversation);
    internal sealed record TalkTicketResponse(string Ticket, int ExpiresInSeconds);

    internal sealed class TalkTicketStore(TimeProvider? clock = null)
    {
        internal static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);
        private const int MaxPendingTickets = 4_096;
        internal const int MaxTicketsPerPrincipal = 32;

        private readonly TimeProvider _clock = clock ?? TimeProvider.System;
        private readonly ConcurrentDictionary<string, Entry> _tickets = new(StringComparer.Ordinal);

        private sealed record Entry(Caller Caller, ConversationId Conversation, DateTimeOffset ExpiresAt);

        public (string Ticket, int ExpiresInSeconds) Issue(Caller caller, ConversationId conversation)
        {
            ArgumentNullException.ThrowIfNull(caller);
            var now = _clock.GetUtcNow();
            PruneExpired(now);

            if (_tickets.Count >= MaxPendingTickets)
            {
                throw new InvalidOperationException("Too many pending voice tickets; try again shortly.");
            }

            var principalKey = caller.For?.Principal ?? caller.Brain.Value;
            var activeForPrincipal = _tickets.Values.Count(v =>
                string.Equals(v.Caller.For?.Principal ?? v.Caller.Brain.Value, principalKey, StringComparison.Ordinal)
                && v.ExpiresAt > now);
            if (activeForPrincipal >= MaxTicketsPerPrincipal)
            {
                throw new InvalidOperationException("Too many active voice tickets for this account; try again shortly.");
            }

            var ticket = CreateOpaqueToken();
            _tickets[ticket] = new Entry(caller, conversation, now + DefaultTtl);
            return (ticket, (int)DefaultTtl.TotalSeconds);
        }

        public bool TryRedeem(string? ticket, ConversationId conversation, [NotNullWhen(true)] out Caller? caller)
        {
            caller = null;
            if (string.IsNullOrWhiteSpace(ticket) || !_tickets.TryRemove(ticket.Trim(), out var entry))
            {
                return false;
            }

            if (entry.ExpiresAt <= _clock.GetUtcNow() || entry.Conversation != conversation)
            {
                return false;
            }

            caller = entry.Caller;
            return true;
        }

        private static string CreateOpaqueToken()
        {
            Span<byte> bytes = stackalloc byte[32];
            RandomNumberGenerator.Fill(bytes);
            return Base64Url.EncodeToString(bytes);
        }

        private void PruneExpired(DateTimeOffset now)
        {
            foreach (var pair in _tickets)
            {
                if (pair.Value.ExpiresAt <= now) { _tickets.TryRemove(pair.Key, out _); }
            }
        }
    }

    internal interface ITalkToolSessionCallbacks
    {
        Task SendEventAsync(TalkEvent ev, CancellationToken ct);
        Task<string> ExecuteBrainTurnAsync(string request, CancellationToken ct, Func<TalkTool, CancellationToken, Task> onTool);
        bool AllowPrivateOwnerTools(string? speakerId) => true;
        Task<(bool Allowed, string? DenialReason)> AuthorizeLocalToolAsync(string toolName, bool isPrivate, CancellationToken ct)
            => Task.FromResult<(bool, string?)>((true, null));
    }

    internal sealed partial class TalkToolDispatcher(
        ITalkToolSessionCallbacks callbacks,
        IRealtimeClientSession session,
        ILogger? logger,
        int maxBrainTurnCalls = TalkToolDispatcher.MaxBrainTurnCallsPerSession,
        IReadOnlyDictionary<string, AIFunction>? curatedTools = null)
    {
        internal const string BrainTurnToolName = "run_brain_turn";
        internal const int MaxBrainTurnCallsPerSession = 24;
        private const int MaxHandledToolCallsPerSession = 64;

        private readonly ConcurrentDictionary<string, byte> _handledCallIds = new(StringComparer.Ordinal);
        private readonly Lock _gate = new();
        private int _brainTurnCount;
        private CancellationTokenSource? _currentCts;
        private Task? _currentTask;

        internal static AITool CreateBrainTurnTool()
            => AIFunctionFactory.Create(
                (string request) => request,
                name: BrainTurnToolName,
                description: "Delegate a request to the OS brain (DeepSeek + OS tools, memory, web search, and apps). Use this whenever the user asks to run tools, inspect memory, search the web, or open/build apps.");

        internal static IReadOnlyList<AITool> CreateCuratedVoiceTools(INeuronProxies brain, BrainId brainId)
            => TalkCuratedTools.CreateCuratedVoiceTools(brain, brainId);

        internal static Task<(bool Found, string Result)> TryExecuteCuratedToolAsync(
            INeuronProxies brain, BrainId brainId, string toolName, JsonElement? arguments, CancellationToken ct)
            => TalkCuratedTools.TryExecuteCuratedToolAsync(brain, brainId, toolName, arguments, ct);

        internal static Task<string> ExecuteBrainTurnAsync(
            ChatThreadHandle conversation, IIntoChatOSBrains brains, string brainId, string request, CancellationToken ct,
            Func<TalkTool, CancellationToken, Task>? onToolEvent = null, ILogger? chatLogger = null)
            => TalkBrainTurnExecutor.ExecuteAsync(conversation, brains, brainId, request, ct, onToolEvent, chatLogger);

        internal static string? ExtractToolRequest(FunctionCallContent call, string? fallbackHeard)
        {
            if (call.Arguments is { Count: > 0 } args)
            {
                if (args.TryGetValue("request", out var explicitArg) && TryReadNonEmpty(explicitArg, out var explicitText)) { return explicitText; }
                foreach (var entry in args.Values) { if (TryReadNonEmpty(entry, out var text)) { return text; } }
            }

            return fallbackHeard;
        }

        public void DispatchInBackground(
            IReadOnlyList<FunctionCallContent> calls, Func<string?> peekHeard, Action markDelegated,
            CancellationToken sessionCt, Func<string?>? peekSpeaker = null)
        {
            CancellationTokenSource? priorCts;
            var nextCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
            lock (_gate)
            {
                priorCts = _currentCts;
                _currentCts = nextCts;
                _currentTask = Task.Run(() => RunBackgroundBatchAsync(calls, peekHeard, markDelegated, nextCts, sessionCt, peekSpeaker), CancellationToken.None);
            }

            CancelSafe(priorCts);
        }

        private async Task RunBackgroundBatchAsync(
            IReadOnlyList<FunctionCallContent> calls, Func<string?> peekHeard, Action markDelegated,
            CancellationTokenSource nextCts, CancellationToken sessionCt, Func<string?>? peekSpeaker)
        {
            try
            {
                if (await ExecuteCallsAsync(calls, peekHeard, markDelegated, nextCts.Token, sessionCt, peekSpeaker).ConfigureAwait(false)
                    && !nextCts.IsCancellationRequested)
                {
                    await session.SendAsync(new CreateResponseRealtimeClientMessage(), nextCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception error) when (error is HttpRequestException or IOException or System.Net.WebSockets.WebSocketException or InvalidOperationException or TimeoutException) { if (logger is not null) { WarnBackgroundExec(logger, error); } }
            finally
            {
                lock (_gate) { if (ReferenceEquals(_currentCts, nextCts)) { _currentCts = null; } }
                nextCts.Dispose();
            }
        }

        internal async Task<bool> ExecuteCallsAsync(
            IEnumerable<FunctionCallContent> calls, Func<string?> peekHeard, Action markDelegated,
            CancellationToken ct, CancellationToken sessionCt = default, Func<string?>? peekSpeaker = null)
        {
            var executedAny = false;
            foreach (var call in calls)
            {
                ct.ThrowIfCancellationRequested();
                var callId = string.IsNullOrWhiteSpace(call.CallId) ? Guid.NewGuid().ToString("N") : call.CallId;
                if (_handledCallIds.ContainsKey(callId) || (_handledCallIds.Count < MaxHandledToolCallsPerSession && !_handledCallIds.TryAdd(callId, 0)))
                {
                    continue;
                }

                executedAny = true;
                await callbacks.SendEventAsync(new TalkState("thinking"), sessionCt).ConfigureAwait(false);
                var resultText = await ExecuteSingleCallAsync(call, peekHeard, markDelegated, ct, sessionCt, peekSpeaker).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                await session.SendAsync(new CreateConversationItemRealtimeClientMessage(new RealtimeConversationItem([new FunctionResultContent(callId, resultText)])), ct).ConfigureAwait(false);
            }

            return executedAny;
        }

        public void CancelActive()
        {
            CancellationTokenSource? toCancel;
            lock (_gate) { toCancel = _currentCts; _currentCts = null; }
            CancelSafe(toCancel);
        }

        public async Task CancelAndDrainAsync()
        {
            CancellationTokenSource? toCancel;
            Task? toAwait;
            lock (_gate) { toCancel = _currentCts; _currentCts = null; toAwait = _currentTask; _currentTask = null; }
            CancelSafe(toCancel);
            if (toAwait is not null)
            {
                try { await toAwait.ConfigureAwait(false); }
                catch (OperationCanceledException ex) { _ = ex; }
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Voice tool boundary converts brain turn failure into spoken fallback text.")]
        private async Task<string> ExecuteSingleCallAsync(
            FunctionCallContent call, Func<string?> peekHeard, Action markDelegated,
            CancellationToken ct, CancellationToken sessionCt, Func<string?>? peekSpeaker)
        {
            if (!callbacks.AllowPrivateOwnerTools(peekSpeaker?.Invoke()))
            {
                return "Private owner memory and brain tools are disabled while multiple people or guests are in the call.";
            }
            var (allowed, denialReason) = await callbacks.AuthorizeLocalToolAsync(call.Name, RequiresPersonApproval(call), ct).ConfigureAwait(false);
            if (!allowed) { return denialReason ?? "Denied locally by brain capability policy."; }
            if (!string.Equals(call.Name, BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
            {
                return await ExecuteCuratedCallAsync(call, markDelegated, ct).ConfigureAwait(false);
            }
            if (!TryReserveBrainTurn()) { return "Voice session tool call limit reached. Ask the user to start a new voice session or continue in text chat."; }
            var request = ExtractToolRequest(call, peekHeard());
            if (string.IsNullOrWhiteSpace(request)) { return "No request was provided for the brain turn."; }
            try
            {
                markDelegated();
                return await callbacks.ExecuteBrainTurnAsync(request, ct, (tool, token) => { token.ThrowIfCancellationRequested(); return callbacks.SendEventAsync(tool, sessionCt); }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { if (logger is not null) { WarnBrainTurnFailed(logger, error); } return "I could not complete that action right now."; }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Voice tool boundary converts arbitrary curated tool failure into spoken error text.")]
        private async Task<string> ExecuteCuratedCallAsync(FunctionCallContent call, Action markDelegated, CancellationToken ct)
        {
            if (curatedTools is null || !curatedTools.TryGetValue(call.Name, out var curatedFn))
            {
                return $"Tool '{call.Name}' is not available in voice mode. Use '{BrainTurnToolName}' to delegate OS actions.";
            }

            try
            {
                markDelegated();
                var fnArgs = call.Arguments is null ? new AIFunctionArguments() : new AIFunctionArguments(call.Arguments);
                var result = await curatedFn.InvokeAsync(fnArgs, ct).ConfigureAwait(false);
                return result?.ToString() ?? "Done.";
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { if (logger is not null) { LogCuratedVoiceToolFailed(logger, error, call.Name); } return $"Tool '{call.Name}' failed: {error.Message}"; }
        }

        private static bool RequiresPersonApproval(FunctionCallContent call)
            => !call.Name.StartsWith("get_", StringComparison.OrdinalIgnoreCase)
                && !call.Name.StartsWith("list_", StringComparison.OrdinalIgnoreCase)
                && !call.Name.StartsWith("read_", StringComparison.OrdinalIgnoreCase)
                && !call.Name.StartsWith("search_", StringComparison.OrdinalIgnoreCase);

        private bool TryReserveBrainTurn()
        {
            while (true)
            {
                var current = Volatile.Read(ref _brainTurnCount);
                if (current >= maxBrainTurnCalls) { return false; }
                if (Interlocked.CompareExchange(ref _brainTurnCount, current + 1, current) == current) { return true; }
            }
        }

        private static bool TryReadNonEmpty(object? value, out string text)
        {
            var raw = value is JsonElement json && json.ValueKind == JsonValueKind.String ? json.GetString() : value?.ToString();
            if (!string.IsNullOrWhiteSpace(raw)) { text = raw.Trim(); return true; }
            text = string.Empty;
            return false;
        }

        private void CancelSafe(CancellationTokenSource? cts)
        {
            if (cts is null) { return; }
            try { cts.Cancel(); }
            catch (ObjectDisposedException error) { if (logger is not null) { WarnDisposedCts(logger, error); } }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: executing curated voice tool '{ToolName}'")]
        private static partial void LogCuratedVoiceToolFailed(ILogger logger, Exception error, string toolName);
        [LoggerMessage(Level = LogLevel.Warning, Message = "running background voice tool execution")]
        private static partial void WarnBackgroundExec(ILogger logger, Exception exception);
        [LoggerMessage(Level = LogLevel.Warning, Message = "executing run_brain_turn from realtime voice session")]
        private static partial void WarnBrainTurnFailed(ILogger logger, Exception exception);
        [LoggerMessage(Level = LogLevel.Warning, Message = "cancelling already-disposed voice tool token")]
        private static partial void WarnDisposedCts(ILogger logger, Exception exception);
    }

    internal static class VoiceAudioDecoder
    {
        internal const int OggOpusSampleRate = 48_000;

        internal static byte[] DecodeToMonoPcm16(DataContent data, int targetSampleRate)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetSampleRate);

            var bytes = data.Data.ToArray();
            if (bytes.Length == 0) { return []; }

            var mediaType = NormalizeMediaType(data.MediaType);
            if (mediaType.StartsWith("audio/pcm", StringComparison.OrdinalIgnoreCase))
            {
                var rate = SpeechEndpoint.ParsePcmRate(data.MediaType!);
                return rate == targetSampleRate ? bytes : Pcm16.Resample(bytes, rate, targetSampleRate);
            }

            if (mediaType is "audio/wav" or "audio/x-wav" or "audio/wave" || LooksLikeWav(bytes)) { return DecodeWav(bytes, targetSampleRate); }
            if (mediaType is "audio/mpeg" or "audio/mp3" || LooksLikeMp3(bytes)) { return DecodeMp3(bytes, targetSampleRate); }
            if (mediaType is "audio/ogg" or "audio/opus" || LooksLikeOgg(bytes)) { return DecodeOpus(bytes, targetSampleRate); }

            throw new NotSupportedException($"Unsupported audio media type '{data.MediaType ?? "unknown"}' for voice decoding.");
        }

        private static byte[] DecodeWav(byte[] bytes, int targetSampleRate)
        {
            using var ms = new MemoryStream(bytes, writable: false);
            using var reader = new WaveFileReader(ms);
            var provider = reader.ToSampleProvider();
            return DecodeFloatStream(Math.Max(1, reader.WaveFormat.Channels), reader.WaveFormat.SampleRate, targetSampleRate, buf => provider.Read(buf.AsSpan()));
        }

        private static byte[] DecodeMp3(byte[] bytes, int targetSampleRate)
        {
            using var ms = new MemoryStream(bytes, writable: false);
            using var mpeg = new MpegFile(ms);
            var rate = mpeg.SampleRate > 0 ? mpeg.SampleRate : targetSampleRate;
            return DecodeFloatStream(Math.Max(1, mpeg.Channels), rate, targetSampleRate, buf => mpeg.ReadSamples(buf, 0, buf.Length));
        }

        internal static void DecodeOggOpus(Stream oggStream, int channels, Action<byte[], int> onPcmBytes, int sampleRate = OggOpusSampleRate)
        {
            ArgumentNullException.ThrowIfNull(oggStream);
            ArgumentNullException.ThrowIfNull(onPcmBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);

            using var decoder = OpusCodecFactory.CreateDecoder(sampleRate, channels);
            var oggIn = new OpusOggReadStream(decoder, oggStream);
            while (oggIn.HasNextPacket)
            {
                var samples = oggIn.DecodeNextPacket();
                if (samples is not { Length: > 0 }) { continue; }
                EmitOggPacket(samples, channels, onPcmBytes);
            }
        }

        private static void EmitOggPacket(short[] samples, int channels, Action<byte[], int> onPcmBytes)
        {
            if (channels == 1)
            {
                var bytes = new byte[samples.Length * sizeof(short)];
                Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
                onPcmBytes(bytes, bytes.Length);
                return;
            }

            var frames = samples.Length / channels;
            var monoBytes = new byte[frames * sizeof(short)];
            for (var f = 0; f < frames; f++)
            {
                var sum = 0;
                for (var c = 0; c < channels; c++) { sum += samples[(f * channels) + c]; }
                BinaryPrimitives.WriteInt16LittleEndian(monoBytes.AsSpan(f * sizeof(short), sizeof(short)), (short)Math.Clamp(sum / channels, short.MinValue, short.MaxValue));
            }

            onPcmBytes(monoBytes, monoBytes.Length);
        }

        internal static int DetectOggOpusChannels(ReadOnlySpan<byte> oggBytes)
        {
            var limit = Math.Min(oggBytes.Length, 512);
            var idx = oggBytes[..limit].IndexOf("OpusHead"u8);
            return idx >= 0 && idx + 9 < oggBytes.Length && oggBytes[idx + 9] is 1 or 2 ? oggBytes[idx + 9] : 1;
        }

        private static string NormalizeMediaType(string? mediaType)
        {
            if (string.IsNullOrWhiteSpace(mediaType)) { return string.Empty; }
            var semi = mediaType.IndexOf(';', StringComparison.Ordinal);
            return (semi >= 0 ? mediaType[..semi] : mediaType).Trim().ToLowerInvariant();
        }

        private static bool LooksLikeWav(ReadOnlySpan<byte> b) => b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WAVE"u8);
        private static bool LooksLikeOgg(ReadOnlySpan<byte> b) => b.Length >= 4 && b[..4].SequenceEqual("OggS"u8);
        private static bool LooksLikeMp3(ReadOnlySpan<byte> b) => (b.Length >= 3 && b[..3].SequenceEqual("ID3"u8)) || (b.Length >= 2 && b[0] == 0xFF && (b[1] & 0xE0) == 0xE0);

        private static byte[] DecodeFloatStream(int channels, int sourceRate, int targetRate, Func<float[], int> readChunk)
        {
            var buffer = new float[4096 * channels];
            using var outMs = new MemoryStream();
            Span<byte> pair = stackalloc byte[2];
            int read;
            while ((read = readChunk(buffer)) > 0)
            {
                var frames = read / channels;
                for (var f = 0; f < frames; f++)
                {
                    var sum = 0f;
                    for (var c = 0; c < channels; c++) { sum += buffer[(f * channels) + c]; }
                    BinaryPrimitives.WriteInt16LittleEndian(pair, (short)Math.Round(Math.Clamp(sum / channels, -1.0f, 1.0f) * short.MaxValue));
                    outMs.Write(pair);
                }
            }

            var pcm = outMs.ToArray();
            return sourceRate == targetRate ? pcm : Pcm16.Resample(pcm, sourceRate, targetRate);
        }

        private static byte[] DecodeOpus(byte[] opusBytes, int targetSampleRate)
        {
            if (LooksLikeOgg(opusBytes))
            {
                var channels = DetectOggOpusChannels(opusBytes);
                using var ms = new MemoryStream(opusBytes, writable: false);
                using var outMs = new MemoryStream();
                DecodeOggOpus(ms, channels, (chunk, count) => outMs.Write(chunk, 0, count));
                var pcm48k = outMs.ToArray();
                return pcm48k.Length == 0 || targetSampleRate == OggOpusSampleRate ? pcm48k : Pcm16.Resample(pcm48k, OggOpusSampleRate, targetSampleRate);
            }

            using var rawDecoder = OpusCodecFactory.CreateDecoder(targetSampleRate, 1);
            var frameSamples = new short[targetSampleRate * 120 / 1000];
            var decodedSamples = rawDecoder.Decode(opusBytes.AsSpan(), frameSamples.AsSpan(), frameSamples.Length, false);
            if (decodedSamples <= 0) { return []; }

            var rawPcm = new byte[decodedSamples * sizeof(short)];
            for (var i = 0; i < decodedSamples; i++) { BinaryPrimitives.WriteInt16LittleEndian(rawPcm.AsSpan(i * 2, 2), frameSamples[i]); }
            return rawPcm;
        }
    }

    internal static class VoiceRealtimeSessionCommands
    {
        internal static async Task SendCancelAndTruncateSafeAsync(
            IRealtimeClientSession session, string? interruptedItemId, int playedAudioMs, ILogger logger, CancellationToken ct)
        {
            try
            {
                if (session.GetService<IInterruptibleRealtimeSession>() is { } interruptible)
                {
                    await interruptible.InterruptAndTruncateAsync(interruptedItemId, playedAudioMs, ct).ConfigureAwait(false);
                    return;
                }

                if (session.GetService<OpenAI.Realtime.RealtimeSessionClient>() is { } rawOpenAi)
                {
                    await rawOpenAi.CancelResponseAsync(ct).ConfigureAwait(false);
                    await rawOpenAi.SendCommandAsync(new OpenAI.Realtime.RealtimeClientCommandOutputAudioBufferClear(), ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(interruptedItemId))
                    {
                        await rawOpenAi.TruncateItemAsync(interruptedItemId, 0, TimeSpan.FromMilliseconds(Math.Max(0, playedAudioMs)), ct).ConfigureAwait(false);
                    }

                    return;
                }

                await session.SendAsync(new RealtimeClientMessage { RawRepresentation = new OpenAI.Realtime.RealtimeClientCommandResponseCancel() }, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Realtime interrupt/cancel signal failed."); }
        }

        internal static async Task SendCreateResponseSafeAsync(IRealtimeClientSession session, ILogger logger, CancellationToken ct)
        {
            try { await session.SendAsync(new CreateResponseRealtimeClientMessage(), ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Realtime response trigger failed."); }
        }

        internal static async Task SendUserPromptAndCreateResponseSafeAsync(
            IRealtimeClientSession session, string prompt, ILogger logger, CancellationToken ct)
        {
            try
            {
                await session.SendAsync(new CreateConversationItemRealtimeClientMessage(new RealtimeConversationItem([new TextContent(prompt)], ChatRole.User.Value)), ct).ConfigureAwait(false);
                await session.SendAsync(new CreateResponseRealtimeClientMessage(), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Realtime text-prompt response trigger failed."); }
        }

        internal static bool IsBargeInSignal(RealtimeServerMessage message)
            => message.Type == VoiceRealtimeMessageTypes.Interrupted
                || message.RawRepresentation is OpenAI.Realtime.RealtimeServerUpdateInputAudioBufferSpeechStarted;
    }

    internal sealed record ConversationToolEvent(string Id, string Name, string Status, string? Label = null);

    internal sealed class ConversationChatClient(
        ChatThreadHandle conversation,
        object? brain = null,
        Func<ConversationToolEvent, CancellationToken, Task>? onTool = null,
        IChatClient? assistantChat = null) : IChatClient
    {
        public const string SystemInstructionMetadataKey = "intochat.system_instruction";
        public const string VoiceTurnMetadataKey = "intochat.voice_turn";
        public const string SuppressUserTranscriptMetadataKey = "intochat.suppress_user_transcript";

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            _ = brain;
            _ = onTool;
            if (assistantChat is not null)
            {
                var merged = options?.Clone() ?? new ChatOptions();
                if (string.IsNullOrWhiteSpace(merged.ConversationId)) { merged.ConversationId = conversation.ThreadKey; }
                return await assistantChat.GetResponseAsync(messages, merged, cancellationToken).ConfigureAwait(false);
            }

            var prompt = messages.LastOrDefault(static m => m.Role == ChatRole.User)?.Text ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(prompt))
            {
                await conversation.SayAsync(prompt, ct: cancellationToken).ConfigureAwait(false);
            }
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Empty));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (assistantChat is not null)
            {
                var merged = options?.Clone() ?? new ChatOptions();
                if (string.IsNullOrWhiteSpace(merged.ConversationId)) { merged.ConversationId = conversation.ThreadKey; }
                await foreach (var update in assistantChat.GetStreamingResponseAsync(messages, merged, cancellationToken).ConfigureAwait(false))
                {
                    yield return update;
                }
                yield break;
            }

            var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(response.Text))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => assistantChat?.GetService(serviceType, serviceKey);

        public void Dispose() { }
    }

    internal interface IInterruptibleRealtimeSession
    {
        Task InterruptAndTruncateAsync(string? itemId, int audioEndMs, CancellationToken ct = default);
    }

    internal static class SpeechEndpoint
    {
        public const int MaxAudioBytes = 25 * 1024 * 1024;

        public static int ParsePcmRate(string? contentType)
        {
            if (string.IsNullOrWhiteSpace(contentType)) { return 16_000; }
            var idx = contentType.IndexOf("rate=", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) { return 16_000; }
            var span = contentType.AsSpan(idx + 5);
            var end = span.IndexOf(';');
            if (end >= 0) { span = span[..end]; }
            return int.TryParse(span.Trim(), out var rate) && rate > 0 ? rate : 16_000;
        }
    }

    internal static class Pcm16
    {
        public static byte[] DownmixToMono(ReadOnlySpan<byte> interleavedPcm16, int channels)
        {
            if (channels <= 1) { return interleavedPcm16.ToArray(); }
            var frameSize = channels * 2;
            var frameCount = interleavedPcm16.Length / frameSize;
            var output = new byte[frameCount * 2];
            for (var i = 0; i < frameCount; i++)
            {
                long sum = 0;
                for (var ch = 0; ch < channels; ch++)
                {
                    var offset = (i * frameSize) + (ch * 2);
                    sum += BitConverter.ToInt16(interleavedPcm16.Slice(offset, 2));
                }
                var sample = (short)Math.Clamp(sum / channels, short.MinValue, short.MaxValue);
                BitConverter.TryWriteBytes(output.AsSpan(i * 2, 2), sample);
            }
            return output;
        }

        public static byte[] Resample(ReadOnlySpan<byte> monoPcm16, int sourceRate, int targetRate)
        {
            if (sourceRate <= 0 || targetRate <= 0 || sourceRate == targetRate || monoPcm16.Length < 2)
            {
                return monoPcm16.ToArray();
            }

            var srcSamples = monoPcm16.Length / 2;
            var dstSamples = Math.Max(1, (int)Math.Round(srcSamples * (double)targetRate / sourceRate));
            var output = new byte[dstSamples * 2];
            for (var i = 0; i < dstSamples; i++)
            {
                var srcPos = i * (double)sourceRate / targetRate;
                var idx = Math.Min((int)srcPos, srcSamples - 1);
                var sample = BitConverter.ToInt16(monoPcm16.Slice(idx * 2, 2));
                BitConverter.TryWriteBytes(output.AsSpan(i * 2, 2), sample);
            }
            return output;
        }

        public static byte[] WrapWav(ReadOnlySpan<byte> pcm16, int sampleRate, int channels = 1)
        {
            _ = channels;
            using var ms = Pcm16Wav.Wrap(pcm16.ToArray(), sampleRate);
            return ms.ToArray();
        }
    }

    internal static class TalkCuratedTools
    {
        public static IReadOnlyList<AITool> CreateCuratedVoiceTools(INeuronProxies brain, BrainId brainId)
        {
            _ = brain;
            _ = brainId;
            return [TalkToolDispatcher.CreateBrainTurnTool()];
        }

        public static Task<(bool Found, string Result)> TryExecuteCuratedToolAsync(
            INeuronProxies brain, BrainId brainId, string toolName, JsonElement? arguments, CancellationToken ct)
        {
            _ = brain;
            _ = brainId;
            _ = toolName;
            _ = arguments;
            _ = ct;
            return Task.FromResult((false, string.Empty));
        }
    }

    internal static class TalkBrainTurnExecutor
    {
        public static async Task<string> ExecuteAsync(
            ChatThreadHandle conversation, IIntoChatOSBrains brains, string brainId, string request, CancellationToken ct,
            Func<TalkTool, CancellationToken, Task>? onToolEvent = null, ILogger? chatLogger = null)
        {
            _ = brains;
            _ = brainId;
            _ = onToolEvent;
            _ = chatLogger;
            await conversation.SayAsync(request, ct: ct).ConfigureAwait(false);
            return "Queued request for the brain.";
        }
    }

    internal static class VoiceContextAssembler
    {
        public static Task<IReadOnlyList<AITool>> BuildVoiceToolsAsync(
            INeuronProxies neuronProxies, BrainId hostBrain, string convKey, object? surface, CallerAuthority edge, ILogger logger, CancellationToken ct)
        {
            _ = convKey;
            _ = surface;
            _ = edge;
            _ = logger;
            _ = ct;
            return Task.FromResult(TalkCuratedTools.CreateCuratedVoiceTools(neuronProxies, hostBrain));
        }

        public static Task<string> BuildInstructionsAsync(
            INeuronProxies neuronProxies, BrainId hostBrain, ChatThreadHandle convSlot, string agentDisplayName,
            bool isSoloOwnerCall, ILogger logger, CancellationToken ct, VoiceLocalePolicy locale, CallerAuthority edge)
        {
            _ = neuronProxies;
            _ = hostBrain;
            _ = convSlot;
            _ = logger;
            _ = ct;
            _ = edge;
            var audience = isSoloOwnerCall ? "the owner in a 1:1 call" : "a multi-participant call";
            return Task.FromResult($"You are {agentDisplayName}, speaking with {audience}. Respond concisely in {locale.IsoCode}.");
        }
    }

    internal static class TalkEndpoint
    {
        public static RealtimeSessionOptions BuildSessionOptions(
            TalkVoice talk, string? voice, string instructions, IReadOnlyList<AITool> tools, bool enableServerVad, string language)
        {
            _ = talk;
            _ = enableServerVad;
            _ = language;
            return new RealtimeSessionOptions
            {
                Voice = voice,
                Instructions = instructions,
                Tools = [.. tools],
            };
        }
    }

    internal interface IVoiceTurnCallbacks
    {
        string? GetLastUtterance() => null;
        Task OnAssistantTextAsync(string turnId, string text, bool isFinal, CancellationToken ct) => Task.CompletedTask;
        Task OnInputTranscriptionAsync(string text, CancellationToken ct) => Task.CompletedTask;
        Task OnInterruptedAsync(CancellationToken ct) => Task.CompletedTask;
        Task OnAssistantReplyFinalAsync(string turnId, string text) => Task.CompletedTask;
    }

    internal sealed class VoiceSessionTurnCoordinator(
        IRealtimeClientSession session,
        ChatThreadHandle conversation,
        TalkVoice talk,
        ICallAudioOutput audioOutput,
        ICallEventSink eventSink,
        TalkToolDispatcher tools,
        CallRecord callRecord,
        TimeProvider clock,
        ILogger logger,
        ConversationFloor? floor = null,
        int outputSampleRate = 24_000,
        string turnIdPrefix = "call",
        IVoiceTurnCallbacks? callbacks = null)
    {
        private readonly ConversationFloor _floor = floor ?? new ConversationFloor(clock);
        private readonly VoiceSessionTurnState _turnState = new();
        private int _turnCounter;

        public bool IsSpeaking => _floor.IsSpeaking;

        public void NoteHeardText(string heard, string? speakerId = null, bool resetReply = false)
            => _turnState.SetHeard(heard, speakerId, resetReply);

        public FloorTransition Interrupt()
        {
            var transition = _floor.BargeIn();
            audioOutput.ClearQueue();
            tools.CancelActive();
            return transition;
        }

        public async Task InterruptAndNotifyAsync(CancellationToken ct)
        {
            var transition = Interrupt();
            var (partialReply, activeTurnId, totalQueuedMs) = _turnState.InterruptAndSnapshot();
            if (!string.IsNullOrWhiteSpace(partialReply))
            {
                var truncated = ConversationFloor.TruncateInterruptedTranscript(partialReply, transition.TruncateAudioMs, totalQueuedMs);
                if (!string.IsNullOrWhiteSpace(truncated))
                {
                    callRecord.Replied(truncated);
                    if (callbacks is not null)
                    {
                        var turnId = !string.IsNullOrWhiteSpace(activeTurnId) ? activeTurnId : $"reply-interrupted-{++_turnCounter}";
                        await callbacks.OnAssistantTextAsync(turnId, truncated, true, ct).ConfigureAwait(false);
                    }
                }
            }

            await VoiceRealtimeSessionCommands.SendCancelAndTruncateSafeAsync(session, transition.InterruptedItemId, transition.TruncateAudioMs, logger, ct).ConfigureAwait(false);
            if (callbacks is not null) { await callbacks.OnInterruptedAsync(ct).ConfigureAwait(false); }
            await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
        }

        public async Task RunAsync(CancellationToken ct)
        {
            await foreach (var message in session.GetStreamingResponseAsync(ct).ConfigureAwait(false))
            {
                await HandleMessageAsync(message, ct).ConfigureAwait(false);
            }
        }

        private async Task HandleMessageAsync(RealtimeServerMessage message, CancellationToken ct)
        {
            if (VoiceRealtimeSessionCommands.IsBargeInSignal(message)) { await InterruptAndNotifyAsync(ct).ConfigureAwait(false); return; }
            if (message.Type == VoiceRealtimeMessageTypes.ToolEvent && message.RawRepresentation is TalkTool toolEvent)
            {
                await eventSink.PublishToolAsync(toolEvent.CallId, toolEvent.Name, toolEvent.Status, toolEvent.Label, ct).ConfigureAwait(false);
                return;
            }
            if (message is ErrorRealtimeServerMessage err)
            {
                await eventSink.PublishErrorAsync(string.IsNullOrWhiteSpace(err.Error?.Message) ? "Voice session error." : err.Error!.Message!, ct).ConfigureAwait(false);
                return;
            }
            await HandleTurnMessageAsync(message, ct).ConfigureAwait(false);
        }

        private async Task HandleTurnMessageAsync(RealtimeServerMessage message, CancellationToken ct)
        {
            if (message is InputAudioTranscriptionRealtimeServerMessage input
                && message.Type == RealtimeServerMessageType.InputAudioTranscriptionCompleted
                && !string.IsNullOrWhiteSpace(input.Transcription)
                && callbacks is not null)
            {
                _floor.BeginThinking();
                await callbacks.OnInputTranscriptionAsync(input.Transcription.Trim(), ct).ConfigureAwait(false);
                return;
            }
            if (message is ResponseOutputItemRealtimeServerMessage outputItem
                && message.Type == RealtimeServerMessageType.ResponseOutputItemDone
                && outputItem.Item?.Contents is { Count: > 0 } itemContents)
            {
                _turnState.AddPendingToolCalls(itemContents.OfType<FunctionCallContent>());
                return;
            }
            if (message is OutputTextAudioRealtimeServerMessage output) { await HandleOutputDeltaAsync(message.Type, output, ct).ConfigureAwait(false); return; }
            if (message.Type == RealtimeServerMessageType.ResponseDone) { await HandleResponseDoneAsync(message as ResponseCreatedRealtimeServerMessage, ct).ConfigureAwait(false); }
        }

        private async Task HandleOutputDeltaAsync(RealtimeServerMessageType type, OutputTextAudioRealtimeServerMessage output, CancellationToken ct)
        {
            var activeEpoch = _turnState.BindOrReadEpoch(_floor.CurrentEpoch);
            if (activeEpoch != _floor.CurrentEpoch) { return; }

            if (type == RealtimeServerMessageType.OutputAudioDelta && !string.IsNullOrWhiteSpace(output.Audio))
            {
                await PublishAudioDeltaAsync(activeEpoch, output, ct).ConfigureAwait(false);
                return;
            }

            if (type == RealtimeServerMessageType.OutputTextDelta && !string.IsNullOrEmpty(output.Text))
            {
                var liveText = _turnState.AppendText(output.Text);
                if (!string.IsNullOrWhiteSpace(liveText) && callbacks is not null)
                {
                    await callbacks.OnAssistantTextAsync(_turnState.EnsureReplyTurnId(turnIdPrefix, ref _turnCounter), output.Text, false, ct).ConfigureAwait(false);
                }
            }
            else if (type == RealtimeServerMessageType.OutputAudioTranscriptionDelta && !string.IsNullOrEmpty(output.Text)
                && _turnState.AppendTranscript(output.Text) is { Length: > 0 } && callbacks is not null)
            {
                await callbacks.OnAssistantTextAsync(_turnState.EnsureReplyTurnId(turnIdPrefix, ref _turnCounter), output.Text, false, ct).ConfigureAwait(false);
            }
        }

        private async Task PublishAudioDeltaAsync(long activeEpoch, OutputTextAudioRealtimeServerMessage output, CancellationToken ct)
        {
            byte[] pcm;
            try { pcm = Convert.FromBase64String(output.Audio!); }
            catch (FormatException ex) { logger.LogDebug(ex, "Skipping malformed base64 audio delta."); return; }

            if (pcm.Length < 2 || !_floor.TryAcceptOutboundAudio(activeEpoch, output.ItemId, pcm.Length, outputSampleRate, out var becameSpeaking))
            {
                return;
            }

            _turnState.AddQueuedAudio(pcm.Length, outputSampleRate);
            if (becameSpeaking) { await eventSink.PublishStateAsync("speaking", ct).ConfigureAwait(false); }
            await audioOutput.PublishPcmAsync(pcm, ct).ConfigureAwait(false);
        }

        private async Task HandleResponseDoneAsync(ResponseCreatedRealtimeServerMessage? done, CancellationToken ct)
        {
            if (done?.Status == RealtimeResponseStatus.Cancelled)
            {
                _turnState.Reset();
                await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
                return;
            }

            var allCalls = CollectToolCalls(done);
            if (allCalls.Count > 0)
            {
                _floor.BeginThinking();
                DispatchToolCalls(allCalls, ct);
                return;
            }

            await FinalizeReplyAsync(done, ct).ConfigureAwait(false);
            await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
        }

        private async Task FinalizeReplyAsync(ResponseCreatedRealtimeServerMessage? done, CancellationToken ct)
        {
            var (heard, reply, delegated, activeTurnId, completedEpoch) = _turnState.Complete();
            _floor.CompleteTurn(completedEpoch);
            if (string.IsNullOrWhiteSpace(reply)) { return; }

            callRecord.Replied(reply);
            var replyTurnId = !string.IsNullOrWhiteSpace(activeTurnId)
                ? activeTurnId
                : (!string.IsNullOrWhiteSpace(done?.ResponseId) ? done.ResponseId : $"{turnIdPrefix}-{++_turnCounter}");
            if (callbacks is not null)
            {
                await callbacks.OnAssistantTextAsync(replyTurnId, reply, true, ct).ConfigureAwait(false);
                _ = callbacks.OnAssistantReplyFinalAsync(replyTurnId, reply);
            }

            if (!talk.RecordsItself && !delegated && talk.Model is { Value.Length: > 0 } model)
            {
                var exchangeHeard = !string.IsNullOrWhiteSpace(heard) ? heard : callbacks?.GetLastUtterance();
                if (!string.IsNullOrWhiteSpace(exchangeHeard))
                {
                    try { await conversation.VoicedAsync(exchangeHeard.Trim(), reply, model, replyTurnId, ct).WaitAsync(ct).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogDebug(ex, "Could not persist voice exchange.");
                    }
                }
            }
        }

        private List<FunctionCallContent> CollectToolCalls(ResponseCreatedRealtimeServerMessage? done)
        {
            var calls = new List<FunctionCallContent>(_turnState.TakePendingToolCalls());
            if (done?.Items is not { Count: > 0 } items) { return calls; }

            var seenIds = calls.Select(static c => c.CallId).Where(static id => !string.IsNullOrWhiteSpace(id)).ToHashSet(StringComparer.Ordinal);
            foreach (var fc in items.Where(static i => i.Contents is { Count: > 0 }).SelectMany(static i => i.Contents.OfType<FunctionCallContent>()))
            {
                if (string.IsNullOrWhiteSpace(fc.CallId) || seenIds.Add(fc.CallId)) { calls.Add(fc); }
            }
            return calls;
        }

        private void DispatchToolCalls(IReadOnlyList<FunctionCallContent> allCalls, CancellationToken ct)
        {
            callRecord.UsedTools(allCalls.Select(static c => c.Name));
            var heardAtDispatch = _turnState.PeekHeard();
            var speakerAtDispatch = _turnState.PeekHeardSpeaker();
            tools.DispatchInBackground(allCalls.ToArray(), () => heardAtDispatch, _turnState.MarkDelegatedToBrain, ct, () => speakerAtDispatch);
        }
    }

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

    internal static partial class VoiceSettings
    {
        internal const string VoicePersonaVariable = "ai.voice.persona";
        internal const string DefaultOpenAiRealtimeVoice = "alloy";
        private const int MaxVoiceChars = 128;

        private static readonly HashSet<string> OpenAiRealtimeVoices = new(StringComparer.OrdinalIgnoreCase)
    {
        "alloy", "ash", "ballad", "coral", "echo", "sage", "shimmer", "verse", "marin", "cedar",
    };

        public static string ResolveOpenAiRealtimeVoice(string? raw, string fallback = DefaultOpenAiRealtimeVoice)
        {
            var safeFallback = TryNormalizeOpenAiRealtimeVoice(fallback) ?? DefaultOpenAiRealtimeVoice;
            return TryNormalizeOpenAiRealtimeVoice(raw) ?? safeFallback;
        }

        private static string? TryNormalizeOpenAiRealtimeVoice(string? raw)
        {
            var normalized = NormalizeVoicePersona(raw);
            if (normalized is null) { return null; }
            return OpenAiRealtimeVoices.Contains(normalized) ? normalized.ToLowerInvariant() : null;
        }

        public static async Task<string?> ReadVoicePersonaAsync(
            INeuronProxies? proxies, BrainId brain, CancellationToken ct, ILogger? logger = null)
        {
            if (proxies is null || string.IsNullOrWhiteSpace(brain.Value)) { return null; }

            try
            {
                var settings = await proxies.Get<IUserSettings>(new NeuronId(brain, "os.settings", "settings")).Read().WaitAsync(ct).ConfigureAwait(false);
                var raw = (settings.Variables ?? []).FirstOrDefault(static v => string.Equals(v.Key, VoicePersonaVariable, StringComparison.Ordinal))?.Value;
                return NormalizeVoicePersona(raw);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                if (logger is not null) { LogReadVoicePersonaFailed(logger, error); }
                return null;
            }
        }

        internal static string? NormalizeVoicePersona(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) { return null; }
            var trimmed = raw.Trim();
            if (string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase) || trimmed.Length > MaxVoiceChars || trimmed.Any(char.IsControl))
            {
                return null;
            }

            return trimmed;
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "reading ai.voice.persona from user settings")]
        private static partial void LogReadVoicePersonaFailed(ILogger logger, Exception exception);
    }
}

namespace IntoChat.Software.Calls.Presentation
{
    using IntoChat.Access;
    using IntoChat.Invocation;
    using IntoChat.Sdk.AI.Voice;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Orleans;
    using IntoChat.Software.Calls.Domain;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;
    using IntoChat.Sdk.Settings;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Sdk.AI;
    using IntoChat.Sdk.AI.Models;
    using Microsoft.Extensions.DependencyInjection;
    using IntoChat.Sdk.AI.Agents;
    using IntoChat.Sdk.AI.Knowledge;
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Infrastructure;
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Presentation;
    using IntoChat.Sdk.AI.Media;
    using Microsoft.AspNetCore.Builder;
    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.Routing;
    using IntoChat.Software.Calls.Contracts;
    using System.Net;
    using System.Net.WebSockets;
    using System.Text;
    using System.Threading.Channels;

    internal static class CallActivityNotifier
    {
        public static async Task TryNotifyConversationCallActivityAsync(
            INeuronProxies brains,
            BrainId hostBrain,
            string canonicalConversationId,
            string roomId,
            bool active,
            bool videoEnabled,
            IServiceProvider services,
            ILogger logger,
            string? callHost = null)
        {
            _ = brains;
            try
            {
                var convKey = CallTargetResolver.NormalizeConversationKey(canonicalConversationId, hostBrain.Value);
                using var hostScope = await EnterHostScopeAsync(hostBrain, services).ConfigureAwait(false);
                await ChatThreadHandle.For(brains, hostBrain, convKey)
                    .NotifyCallActivityAsync(roomId, active, videoEnabled, hostBrain: callHost)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Optional shared call activity fanout skipped for room '{RoomId}'.", roomId);
            }
        }

        private static async Task<IDisposable?> EnterHostScopeAsync(BrainId hostBrain, IServiceProvider services)
        {
            var edge = services.GetService<CallerAuthority>();
            if (edge is null) { return null; }

            var callers = services.GetService<ICallerAmbient>();
            if (callers?.Current is { } current && current.Brain != hostBrain)
            {
                return edge.Enter(edge.Module("ino", hostBrain));
            }

            if (callers?.Current is null)
            {
                return edge.Enter(edge.Person(hostBrain.Value, hostBrain.Value, hostBrain));
            }

            return null;
        }

        public static async Task<(string? ModelId, string? Voice)> TryReadBrainVoicePreferencesAsync(
            INeuronProxies brains,
            BrainId brainId,
            ILogger logger,
            CancellationToken ct)
        {
            _ = ct;
            try
            {
                var settings = await brains.Get<IUserSettings>(new NeuronId(brainId, "os.settings", "settings")).Read().ConfigureAwait(false);
                var model = settings.RoleOf(ModelRole.Medium)?.Value;
                var rawVoice = settings.Variables?.FirstOrDefault(static v => string.Equals(v.Key, "ai.voice.persona", StringComparison.Ordinal))?.Value;
                var voice = VoiceSettings.NormalizeVoicePersona(rawVoice);
                return (string.IsNullOrWhiteSpace(model) ? null : model.Trim(), voice);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Could not read voice preferences for brain {BrainId}.", brainId.Value);
                return (null, null);
            }
        }
    }

    internal static class CallTargetResolver
    {
        public static bool TryResolveHostBrain(string? requestedHostBrain, BrainId callerBrain, out BrainId hostBrain)
        {
            if (string.IsNullOrWhiteSpace(requestedHostBrain))
            {
                hostBrain = callerBrain;
                return true;
            }

            var trimmed = requestedHostBrain.Trim();
            if (!BrainId.IsValid(trimmed))
            {
                hostBrain = default;
                return false;
            }

            hostBrain = new BrainId(trimmed);
            return true;
        }

        public static bool TryResolveSharedCallTarget(
            string? requestedHostBrain, string rawConversationId, BrainId callerBrain, out BrainId hostBrain, out string canonicalConversationId)
        {
            var cleanConv = (rawConversationId ?? string.Empty).Trim();
            if (ThreadRef.TryParse(cleanConv, out var thread) && thread.Key.StartsWith(ThreadRef.KeyPrefix, StringComparison.Ordinal))
            {
                hostBrain = thread.Host;
                if (!string.IsNullOrWhiteSpace(requestedHostBrain)
                    && !string.Equals(requestedHostBrain.Trim(), thread.Host.Value, StringComparison.Ordinal)
                    && !TryResolveHostBrain(requestedHostBrain, callerBrain, out hostBrain))
                {
                    canonicalConversationId = string.Empty;
                    return false;
                }
                canonicalConversationId = thread.ShortKey;
                return true;
            }
            if (!TryResolveHostBrain(requestedHostBrain, callerBrain, out hostBrain))
            {
                canonicalConversationId = string.Empty;
                return false;
            }
            canonicalConversationId = ThreadRef.Local(hostBrain, cleanConv).ShortKey;
            return true;
        }

        public static string NormalizeRoomId(string rawRoomId, string canonicalConversationId)
        {
            var trimmed = (rawRoomId ?? string.Empty).Trim();
            if (trimmed.StartsWith("call-", StringComparison.OrdinalIgnoreCase))
            {
                var body = trimmed["call-".Length..];
                if (ThreadRef.TryParse(body, out var parsed))
                {
                    return $"call-{SanitizeRunSegment(parsed.ShortKey)}";
                }
            }

            return trimmed.Contains('/', StringComparison.Ordinal)
                ? $"call-{SanitizeRunSegment(canonicalConversationId)}"
                : trimmed;
        }

        public static string FormatCallMessageId(string? roomId, string turnOrCallId)
        {
            var safeRoom = SanitizeRunSegment(string.IsNullOrWhiteSpace(roomId) ? "room" : roomId);
            var safeTurn = SanitizeRunSegment(turnOrCallId);
            return $"call-{safeRoom}-{safeTurn}/user";
        }

        public static string NormalizeConversationKey(string conversationId, string brainId)
        {
            var clean = (conversationId ?? string.Empty).Trim().TrimStart('/');
            if (!string.IsNullOrWhiteSpace(brainId))
            {
                var brainPrefix = brainId.Trim() + "/";
                if (clean.StartsWith(brainPrefix, StringComparison.Ordinal))
                {
                    clean = clean[brainPrefix.Length..].TrimStart('/');
                }
            }

            const string conversationsPrefix = "conversations/";
            while (clean.StartsWith(conversationsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                clean = clean[conversationsPrefix.Length..].TrimStart('/');
            }

            if (string.IsNullOrWhiteSpace(clean)) { clean = "main"; }
            return $"{conversationsPrefix}{clean}";
        }

        private static string SanitizeRunSegment(string value) => value.Trim().Replace('/', '-');
    }

    internal static class CallsArchiveAndInviteEndpoints
    {
        public static void MapCallsArchiveAndInviteEndpoints(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet("/ai/calls/archive", HandleListArchiveAsync);
            endpoints.MapGet("/ai/calls/archive/{roomId}", HandleReadArchiveAsync);
            endpoints.MapPost("/ai/calls/sync", HandleSyncAsync);
            endpoints.MapGet("/ai/calls/{roomId}/transcript", HandleTranscriptAsync);
            endpoints.MapPost("/ai/calls/{roomId}/invite", HandleInviteAsync);
            endpoints.MapPost("/ai/calls/join-by-invite", HandleJoinByInviteAsync);
        }

        private static async Task<IResult> HandleListArchiveAsync(HttpContext http, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            var archive = http.RequestServices.GetRequiredService<CallArchiveGateway>();
            var items = await archive.ListLocalAsync(caller.Brain, 50, ct).ConfigureAwait(false);
            return Results.Json(items, PluginsMediaJsonContext.Default.CallArchiveItemArray);
        }

        private static async Task<IResult> HandleReadArchiveAsync(HttpContext http, string roomId, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            var archive = http.RequestServices.GetRequiredService<CallArchiveGateway>();
            var record = await archive.ReadLocalAsync(caller.Brain, roomId.Trim(), ct).ConfigureAwait(false);
            return record is null ? Results.NotFound() : Results.Json(record, PluginsMediaJsonContext.Default.CallRecordDto);
        }

        private static async Task<IResult> HandleSyncAsync(HttpContext http, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            var sync = http.RequestServices.GetRequiredService<CallArchiveSync>();
            var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.SyncCallsRequest, ct).ConfigureAwait(false);
            var hosts = (req?.HostBrains ?? [])
                .Where(static id => !string.IsNullOrWhiteSpace(id) && BrainId.IsValid(id.Trim()))
                .Select(static id => new BrainId(id.Trim()))
                .ToArray();
            var result = await sync.SyncAsync(caller.Brain, caller.For?.Account ?? caller.Brain.Value, hosts, ct).ConfigureAwait(false);
            return Results.Json(result, PluginsMediaJsonContext.Default.CallArchiveSyncResult);
        }

        private static async Task<IResult> HandleTranscriptAsync(
            HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            if (string.IsNullOrWhiteSpace(roomId)) { return CallsEndpoints.BadError("roomId is required."); }
            if (!CallTargetResolver.TryResolveHostBrain(http.Request.Query["hostBrain"].FirstOrDefault(), caller.Brain, out var hostBrain))
            {
                return CallsEndpoints.BadError("Invalid hostBrain.");
            }

            try
            {
                var status = await handler.GetRoomStatusAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
                if (status is null) { return Results.NotFound(); }
                var lines = await handler.ReadTranscriptAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
                return Results.Json(lines, PluginsMediaJsonContext.Default.CallTranscriptLineArray);
            }
            catch (UnauthorizedAccessException ex) { return CallsEndpoints.Forbidden(ex); }
        }

        private static async Task<IResult> HandleInviteAsync(
            HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            if (string.IsNullOrWhiteSpace(roomId)) { return CallsEndpoints.BadError("roomId is required."); }
            var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.CreateInviteRequest, ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId)) { return CallsEndpoints.BadError("conversationId is required."); }
            if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost)) { return CallsEndpoints.BadError("Invalid hostBrain."); }
            if (!CallTargetResolver.TryResolveSharedCallTarget(null, req.ConversationId, callHost, out _, out var canonicalConvId))
            {
                return CallsEndpoints.BadError("Invalid conversationId.");
            }

            try
            {
                var canonicalRoomId = CallTargetResolver.NormalizeRoomId(roomId, canonicalConvId);
                var ttl = TimeSpan.FromMinutes(req.TtlMinutes is > 0 and <= 1440 ? req.TtlMinutes.Value : 120);
                var invite = await handler.CreateInviteAsync(CallId.From(canonicalRoomId), canonicalConvId, ttl, ct, hostBrain: callHost).ConfigureAwait(false);
                return Results.Json(invite, PluginsMediaJsonContext.Default.CallInviteTicket);
            }
            catch (UnauthorizedAccessException ex) { return CallsEndpoints.Forbidden(ex); }
        }

        private static async Task<IResult> HandleJoinByInviteAsync(HttpContext http, JoinCallHandler handler, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller || GuestSurface.Is(caller)) { return Results.Unauthorized(); }
            var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.JoinByInviteRequest, ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.InviteCode)) { return CallsEndpoints.BadError("inviteCode is required."); }

            try
            {
                var ticket = await handler.JoinByInviteAsync(
                    req.InviteCode.Trim(), req.DisplayName ?? caller.Brain.Value, ct, ParticipantId.From(caller.Brain.Value)).ConfigureAwait(false);
                return ticket is null
                    ? Results.Json(new CallErrorResponse("Invite code is invalid or expired."), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status404NotFound)
                    : Results.Json(ticket, PluginsMediaJsonContext.Default.RoomJoinToken);
            }
            catch (UnauthorizedAccessException ex) { return CallsEndpoints.Forbidden(ex); }
        }
    }

    internal static class CallsCallerHttpExtensions
    {
        public static Caller? GetStampedCaller(this HttpContext http)
        {
            ArgumentNullException.ThrowIfNull(http);
            return http.RequestServices.GetService<ICallerAmbient>()?.Current;
        }
    }

    internal static class CallsEndpoints
    {
        public static void MapCallsEndpoints(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapPost("/ai/calls/join", HandleJoinAsync);
            endpoints.MapPost("/ai/calls/assistant", HandleAssistantAsync);
            endpoints.MapPost("/ai/calls/leave", HandleLeaveAsync);
            endpoints.MapGet("/ai/calls/readiness", HandleReadinessAsync);
            endpoints.MapPost("/ai/calls/start", HandleStartAsync);
            endpoints.MapGet("/ai/calls/{roomId}", HandleGetRoomAsync);
            endpoints.MapCallsArchiveAndInviteEndpoints();
        }

        internal static IResult BadError(string message)
            => Results.Json(new CallErrorResponse(message), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status400BadRequest);

        internal static IResult Forbidden(UnauthorizedAccessException ex)
            => Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);

        private static async Task<IResult> HandleJoinAsync(
            HttpContext http, JoinCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            JoinCallRequest? req;
            try { req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.JoinCallRequest, ct).ConfigureAwait(false); }
            catch (JsonException) { return BadError("Invalid JSON body."); }

            if (req is null || string.IsNullOrWhiteSpace(req.RoomId) || string.IsNullOrWhiteSpace(req.ConversationId))
            {
                return BadError("roomId and conversationId are required.");
            }
            if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost)) { return BadError("Invalid hostBrain."); }
            if (!CallTargetResolver.TryResolveSharedCallTarget(null, req.ConversationId, callHost, out _, out var canonicalConvId)) { return BadError("Invalid conversationId."); }

            var convHost = CallTargetResolver.TryResolveHostBrain(req.ConversationHost, callHost, out var resolved) ? resolved : callHost;
            return await ExecuteJoinAsync(http, caller, req, callHost, convHost, canonicalConvId, handler, brains, loggerFactory, ct).ConfigureAwait(false);
        }

        private static async Task<IResult> ExecuteJoinAsync(
            HttpContext http, Caller caller, JoinCallRequest req, BrainId callHost, BrainId convHost, string canonicalConvId,
            JoinCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct)
        {
            var canonicalRoomId = CallTargetResolver.NormalizeRoomId(req.RoomId, canonicalConvId);
            var participant = new Participant(
                ParticipantId.From(caller.Brain.Value),
                string.IsNullOrWhiteSpace(req.DisplayName) ? caller.Brain.Value : req.DisplayName.Trim(),
                ParticipantKind.Human);
            var logger = loggerFactory.CreateLogger(nameof(CallsEndpoints));
            var (resolvedModel, resolvedVoice) = await ResolveVoicePrefsAsync(brains, caller.Brain, req.ModelId, req.Voice, logger, ct).ConfigureAwait(false);

            try
            {
                var ticket = await handler.HandleAsync(
                    CallId.From(canonicalRoomId), canonicalConvId, participant, ct,
                    req.IncludeIno, caller.Brain.Value, callHost, resolvedModel, resolvedVoice).ConfigureAwait(false);
                var roomStatus = await handler.GetRoomStatusAsync(CallId.From(canonicalRoomId), ct, hostBrain: callHost).ConfigureAwait(false);
                await CallActivityNotifier.TryNotifyConversationCallActivityAsync(
                    brains, convHost, canonicalConvId, canonicalRoomId, true, roomStatus?.VideoEnabled ?? false, http.RequestServices, logger, callHost.Value).ConfigureAwait(false);
                return Results.Json(ticket, PluginsMediaJsonContext.Default.RoomJoinToken);
            }
            catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
        }

        private static async Task<(string? ModelId, string? Voice)> ResolveVoicePrefsAsync(
            INeuronProxies brains, BrainId brain, string? model, string? voice, ILogger logger, CancellationToken ct)
        {
            if (!string.IsNullOrWhiteSpace(model) && !string.IsNullOrWhiteSpace(voice)) { return (model, voice); }
            var (userModel, userVoice) = await CallActivityNotifier.TryReadBrainVoicePreferencesAsync(brains, brain, logger, ct).ConfigureAwait(false);
            return (model ?? userModel, voice ?? userVoice);
        }

        private static async Task<IResult> HandleAssistantAsync(HttpContext http, JoinCallHandler handler, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.SummonInoRequest, ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.RoomId)) { return BadError("roomId is required."); }
            if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost)) { return BadError("Invalid hostBrain."); }

            try
            {
                var dispatch = await handler.SummonInoAsync(callHost, CallId.From(req.RoomId.Trim()), ct).ConfigureAwait(false);
                return dispatch.Dispatched
                    ? Results.Json(dispatch, PluginsMediaJsonContext.Default.AgentDispatchResult)
                    : Results.Problem(title: "The assistant could not join", detail: dispatch.Error, statusCode: StatusCodes.Status502BadGateway);
            }
            catch (InvalidOperationException ex) { return Results.Json(new CallErrorResponse(ex.Message), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status404NotFound); }
            catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
        }

        private static async Task<IResult> HandleLeaveAsync(
            HttpContext http, JoinCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.LeaveCallRequest, ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.RoomId)) { return BadError("roomId is required."); }
            if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost)) { return BadError("Invalid hostBrain."); }

            var convHost = CallTargetResolver.TryResolveHostBrain(req.ConversationHost, callHost, out var resolved) ? resolved : callHost;
            var cleanRoomId = CallTargetResolver.NormalizeRoomId(req.RoomId, "main");
            try
            {
                await handler.LeaveAsync(CallId.From(cleanRoomId), ParticipantId.From(caller.Brain.Value), ct, hostBrain: callHost).ConfigureAwait(false);
                var status = await handler.GetRoomStatusAsync(CallId.From(cleanRoomId), ct, hostBrain: callHost).ConfigureAwait(false);
                var convId = !string.IsNullOrWhiteSpace(req.ConversationId) ? req.ConversationId.Trim() : status?.ConversationId;
                if (status is { HumanCount: 0 } && !string.IsNullOrWhiteSpace(convId))
                {
                    _ = CallActivityNotifier.TryNotifyConversationCallActivityAsync(
                        brains, convHost, convId, cleanRoomId, false, false, http.RequestServices, loggerFactory.CreateLogger(nameof(CallsEndpoints)), callHost.Value);
                }
                return Results.NoContent();
            }
            catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
        }

        private static async Task<IResult> HandleReadinessAsync(HttpContext http, StartCallHandler handler, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            var readiness = await handler.GetReadinessAsync(caller.Brain.Value, ct).ConfigureAwait(false);
            return Results.Json(readiness, PluginsMediaJsonContext.Default.VoiceReadiness);
        }

        private static async Task<IResult> HandleStartAsync(
            HttpContext http, StartCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.StartCallRequest, ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId)) { return BadError("conversationId is required."); }
            if (!CallTargetResolver.TryResolveSharedCallTarget(req.HostBrain, req.ConversationId, caller.Brain, out var convHost, out var canonicalConvId)) { return BadError("Invalid hostBrain."); }
            var pref = req.Mode?.Trim().ToLowerInvariant() switch
            {
                "cloud" or "webrtc" => VoiceModePreference.CloudWebRtc,
                "local" => VoiceModePreference.LocalPipeline,
                "peer" or "group" => VoiceModePreference.PeerRoom,
                _ => VoiceModePreference.Auto,
            };
            try
            {
                var canonicalRoomId = string.IsNullOrWhiteSpace(req.RoomId) ? null : CallTargetResolver.NormalizeRoomId(req.RoomId, canonicalConvId);
                var plan = await handler.HandleAsync(caller, canonicalConvId, pref, req.IncludeIno, canonicalRoomId, ct, req.VideoEnabled, convHost).ConfigureAwait(false);
                if (plan.RoomId is { Length: > 0 } startedRoomId)
                {
                    await CallActivityNotifier.TryNotifyConversationCallActivityAsync(
                        brains, convHost, canonicalConvId, startedRoomId, true, req.VideoEnabled, http.RequestServices, loggerFactory.CreateLogger(nameof(CallsEndpoints)), caller.Brain.Value).ConfigureAwait(false);
                }
                return Results.Json(plan, PluginsMediaJsonContext.Default.CallLaunchPlan);
            }
            catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
        }

        private static async Task<IResult> HandleGetRoomAsync(HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct)
        {
            if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
            if (string.IsNullOrWhiteSpace(roomId)) { return BadError("roomId is required."); }
            if (!CallTargetResolver.TryResolveHostBrain(http.Request.Query["hostBrain"].FirstOrDefault(), caller.Brain, out var hostBrain))
            {
                return BadError("Invalid hostBrain.");
            }

            try
            {
                var status = await handler.GetRoomStatusAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
                return status is null ? Results.NotFound() : Results.Json(status, PluginsMediaJsonContext.Default.CallRoomStatus);
            }
            catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
        }
    }

    internal sealed record JoinCallRequest(
        string RoomId,
        string ConversationId,
        string? DisplayName = null,
        bool? IncludeIno = null,
        string? HostBrain = null,
        string? ConversationHost = null,
        string? ModelId = null,
        string? Voice = null);

    internal sealed record LeaveCallRequest(
        string RoomId,
        string? HostBrain = null,
        string? ConversationHost = null,
        string? ConversationId = null);

    internal sealed record SummonInoRequest(string RoomId, string? HostBrain = null);

    internal sealed record SyncCallsRequest(string[] HostBrains);

    internal sealed record CreateInviteRequest(
        string ConversationId,
        int? TtlMinutes = null,
        string? HostBrain = null,
        string? ConversationHost = null);

    internal sealed record JoinByInviteRequest(string InviteCode, string? DisplayName = null);

    internal sealed record StartCallRequest(
        string ConversationId,
        string? Mode = null,
        bool IncludeIno = true,
        string? RoomId = null,
        bool VideoEnabled = false,
        string? HostBrain = null);

    internal static class TalkWebSocketEndpoint
    {
        internal const string Route = "/ai/talk";
        private const int MaxMessageBytes = 256 * 1024;
        private const int MaxTranscribeBytes = 10 * 1024 * 1024;
        private static readonly TimeSpan BargeInDuration = TimeSpan.FromMilliseconds(110);

        public static void MapTalkEndpoint(this IEndpointRouteBuilder endpoints)
        {
            ArgumentNullException.ThrowIfNull(endpoints);
            endpoints.MapGet(Route, HandleAsync);
            endpoints.MapPost("/ai/talk/ticket", HandleMintTicketAsync);
            endpoints.MapPost("/ai/transcribe", HandleTranscribeAsync);
        }

        internal static async Task<IResult> HandleMintTicketAsync(
            HttpContext http,
            TalkTicketStore tickets,
            CancellationToken ct)
        {
            http.Response.Headers.CacheControl = "no-store";
            var caller = http.GetStampedCaller()
                ?? (http.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
                    ? Caller.OfPerson(new BrainId(IntoChatOSNames.DefaultOwnerBrainId), IntoChatOSNames.DefaultOwnerBrainId)
                    : null);
            if (caller is null) { return Results.Unauthorized(); }

            string? rawConv = null;
            if (http.Request.ContentLength is > 0 || http.Request.HasJsonContentType())
            {
                try
                {
                    var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.TalkTicketRequest, ct).ConfigureAwait(false);
                    rawConv = req?.Conversation;
                }
                catch (JsonException)
                {
                    return CallsEndpoints.BadError("Invalid JSON body for /ai/talk/ticket.");
                }
            }

            if (string.IsNullOrWhiteSpace(rawConv))
            {
                rawConv = http.Request.Query["conversation"].FirstOrDefault();
            }

            ConversationId convId;
            if (string.IsNullOrWhiteSpace(rawConv) || string.Equals(rawConv.Trim(), "main", StringComparison.OrdinalIgnoreCase))
            {
                convId = ConversationId.New();
            }
            else if (!ConversationId.TryParse(rawConv.Trim(), out convId))
            {
                convId = ConversationId.New();
            }

            try
            {
                var (ticket, expiresIn) = tickets.Issue(caller, convId);
                return Results.Json(new TalkTicketResponse(ticket, expiresIn), PluginsMediaJsonContext.Default.TalkTicketResponse);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status429TooManyRequests);
            }
        }

        internal static async Task<IResult> HandleTranscribeAsync(
            HttpContext http,
            IVoiceClients voiceClients,
            CancellationToken ct)
        {
            var caller = http.GetStampedCaller()
                ?? (http.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
                    ? Caller.OfPerson(new BrainId(IntoChatOSNames.DefaultOwnerBrainId), IntoChatOSNames.DefaultOwnerBrainId)
                    : null);
            if (caller is null)
            {
                return Results.Unauthorized();
            }

            if (http.Request.ContentLength is > MaxTranscribeBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            byte[] wavBytes;
            var contentType = http.Request.ContentType ?? string.Empty;
            if (contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                    if (!doc.RootElement.TryGetProperty("wavBase64", out var b64Prop)
                        || string.IsNullOrWhiteSpace(b64Prop.GetString()))
                    {
                        return Results.Json(new CallErrorResponse("Missing wavBase64 audio payload."), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status400BadRequest);
                    }

                    wavBytes = Convert.FromBase64String(b64Prop.GetString()!);
                }
                catch (Exception ex) when (ex is JsonException or FormatException)
                {
                    return Results.Json(new CallErrorResponse("Invalid audio JSON or base64 payload."), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status400BadRequest);
                }
            }
            else
            {
                using var ms = new MemoryStream();
                var buffer = new byte[16 * 1024];
                var total = 0;
                while (true)
                {
                    var read = await http.Request.Body.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (read == 0) { break; }
                    total += read;
                    if (total > MaxTranscribeBytes)
                    {
                        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                    }

                    ms.Write(buffer, 0, read);
                }

                wavBytes = ms.ToArray();
            }

            if (wavBytes.Length > MaxTranscribeBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            if (wavBytes.Length < 44)
            {
                return Results.Json(new CallErrorResponse("Audio clip too short."), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status400BadRequest);
            }

            var brainId = caller.Brain.Value;
            var hear = await voiceClients.Hear(brainId, ct).ConfigureAwait(false);
            if (hear.Client is null)
            {
                return Results.Json(
                    new CallErrorResponse(hear.Unavailable ?? "No speech-to-text model (Hear) configured. Enable a voice provider in Settings -> Voice & Calls."),
                    PluginsMediaJsonContext.Default.CallErrorResponse,
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            try
            {
                using var audioStream = new MemoryStream(wavBytes, writable: false);
                var response = await hear.Client.GetTextAsync(audioStream, new SpeechToTextOptions { ModelId = hear.Model?.Value }, ct).ConfigureAwait(false);
                var text = (response.Text ?? string.Empty).Trim();
                return Results.Json(
                    new TranscriptionResponse(text, response.ModelId ?? hear.Model?.Value ?? "stt"),
                    PluginsMediaJsonContext.Default.TranscriptionResponse);
            }
            finally
            {
                if (hear.OwnsClient)
                {
                    hear.Client.Dispose();
                }
            }
        }

        internal static async Task<IResult> HandleAsync(
            HttpContext http,
            TalkTicketStore tickets,
            IVoiceClients voiceClients,
            TimeProvider clock,
            ILoggerFactory loggerFactory,
            CancellationToken ct)
        {
            var rawConversation = http.Request.Query["conversation"].FirstOrDefault();
            ConversationId conversation;
            if (string.IsNullOrWhiteSpace(rawConversation) || string.Equals(rawConversation, "main", StringComparison.OrdinalIgnoreCase))
            {
                conversation = ConversationId.New();
            }
            else if (!ConversationId.TryParse(rawConversation, out conversation))
            {
                return CallsEndpoints.BadError("Valid conversation query parameter is required.");
            }

            if (!TryAuthorize(http, tickets, conversation, out var caller))
            {
                return Results.Unauthorized();
            }

            if (!http.WebSockets.IsWebSocketRequest)
            {
                return CallsEndpoints.BadError("WebSocket upgrade is required for /ai/talk.");
            }

            using var socket = await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            var logger = loggerFactory.CreateLogger("IntoChat.Software.Calls.TalkWebSocket");
            var talk = await voiceClients.Talk(caller!.Brain.Value, conversation, ct).ConfigureAwait(false);
            if (!talk.IsReady)
            {
                await SendEventAsync(socket, new TalkError(talk.Unavailable ?? "Voice mode is not configured."), ct).ConfigureAwait(false);
                if (socket.State == WebSocketState.Open)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "unavailable", ct).ConfigureAwait(false);
                }
                return Results.Empty;
            }

            if (talk.Client is { } realtimeClient)
            {
                var proxies = http.RequestServices?.GetService<INeuronProxies>();
                await RunRealtimeDuplexAsync(socket, caller, conversation, talk, realtimeClient, proxies, logger, ct).ConfigureAwait(false);
            }
            else if (talk.Cascaded is { } cascaded)
            {
                await RunCascadedDuplexAsync(socket, caller, conversation, cascaded, clock, logger, ct).ConfigureAwait(false);
            }

            return Results.Empty;
        }

        internal static bool TryAuthorize(
            HttpContext http,
            TalkTicketStore tickets,
            ConversationId conversation,
            out Caller? caller)
        {
            caller = null;
            var ticket = http.Request.Query["ticket"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(ticket))
            {
                return tickets.TryRedeem(ticket, conversation, out caller);
            }

            if (http.Connection.RemoteIpAddress is { } remoteIp && IPAddress.IsLoopback(remoteIp))
            {
                caller = (http.RequestServices is not null ? http.GetStampedCaller() : null)
                    ?? Caller.OfPerson(new BrainId(IntoChatOSNames.DefaultOwnerBrainId), IntoChatOSNames.DefaultOwnerBrainId);
                return true;
            }

            return false;
        }

        private static async Task RunRealtimeDuplexAsync(
            WebSocket socket,
            Caller caller,
            ConversationId conversation,
            TalkVoice talk,
            IRealtimeClient realtimeClient,
            INeuronProxies? neuronProxies,
            ILogger logger,
            CancellationToken ct)
        {
            var sendGate = new SemaphoreSlim(1, 1);
            try
            {
                var instructions = await BuildInoVoiceInstructionsAsync(neuronProxies, caller.Brain, logger, ct).ConfigureAwait(false);
                var preferredVoice = await VoiceSettings.ReadVoicePersonaAsync(neuronProxies, caller.Brain, ct, logger).ConfigureAwait(false);
                var resolvedVoice = realtimeClient is PersonaPlexRealtimeClient
                    ? (!string.IsNullOrWhiteSpace(preferredVoice) && preferredVoice.EndsWith(".pt", StringComparison.OrdinalIgnoreCase)
                        ? preferredVoice
                        : "NATF2.pt")
                    : VoiceSettings.ResolveOpenAiRealtimeVoice(preferredVoice);

                var options = new RealtimeSessionOptions
                {
                    Voice = resolvedVoice,
                    Instructions = instructions,
                };
                await using var session = await realtimeClient.CreateSessionAsync(options, ct).ConfigureAwait(false);
                await SendEventSafeAsync(socket, sendGate, new TalkState("listening"), ct).ConfigureAwait(false);

                using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var outbound = Task.Run(async () =>
                {
                    await foreach (var message in session.GetStreamingResponseAsync(sessionCts.Token).ConfigureAwait(false))
                    {
                        if (VoiceRealtimeSessionCommands.IsBargeInSignal(message))
                        {
                            await SendEventSafeAsync(socket, sendGate, new TalkCancel(), sessionCts.Token).ConfigureAwait(false);
                            await SendEventSafeAsync(socket, sendGate, new TalkState("listening"), sessionCts.Token).ConfigureAwait(false);
                        }
                        else if (message is ErrorRealtimeServerMessage err)
                        {
                            await SendEventSafeAsync(socket, sendGate, new TalkError(err.Error?.Message ?? "Realtime voice error."), sessionCts.Token).ConfigureAwait(false);
                        }
                        else if (message is InputAudioTranscriptionRealtimeServerMessage input
                            && message.Type == RealtimeServerMessageType.InputAudioTranscriptionCompleted
                            && !string.IsNullOrWhiteSpace(input.Transcription))
                        {
                            await SendEventSafeAsync(socket, sendGate, new TalkHeard(input.Transcription.Trim()), sessionCts.Token).ConfigureAwait(false);
                            await SendEventSafeAsync(socket, sendGate, new TalkState("thinking"), sessionCts.Token).ConfigureAwait(false);
                        }
                        else if (message is OutputTextAudioRealtimeServerMessage output)
                        {
                            if (message.Type == RealtimeServerMessageType.OutputAudioDelta && !string.IsNullOrWhiteSpace(output.Audio))
                            {
                                var pcm = Convert.FromBase64String(output.Audio);
                                if (pcm.Length >= 2)
                                {
                                    await SendEventSafeAsync(socket, sendGate, new TalkState("speaking"), sessionCts.Token).ConfigureAwait(false);
                                    await SendBinarySafeAsync(socket, sendGate, pcm, sessionCts.Token).ConfigureAwait(false);
                                }
                            }
                            else if ((message.Type == RealtimeServerMessageType.OutputTextDelta || message.Type == RealtimeServerMessageType.OutputAudioTranscriptionDelta)
                                && !string.IsNullOrEmpty(output.Text))
                            {
                                await SendEventSafeAsync(socket, sendGate, new TalkReply(output.Text), sessionCts.Token).ConfigureAwait(false);
                            }
                        }
                        else if (message.Type == RealtimeServerMessageType.ResponseDone)
                        {
                            await SendEventSafeAsync(socket, sendGate, new TalkState("listening"), sessionCts.Token).ConfigureAwait(false);
                        }
                    }
                }, CancellationToken.None);

                await RunFullDuplexLoopAsync(
                    socket,
                    caller,
                    sessionCts.Token,
                    onAudioFrame: async (pcm16, token) =>
                    {
                        var resampled = talk.InputRate == 16_000 ? pcm16 : Pcm16.Resample(pcm16, 16_000, talk.InputRate);
                        await session.SendAsync(new InputAudioBufferAppendRealtimeClientMessage(new DataContent(resampled, "audio/pcm")), token).ConfigureAwait(false);
                    },
                    onTextTurn: (text, token) => VoiceRealtimeSessionCommands.SendUserPromptAndCreateResponseSafeAsync(session, text, logger, token),
                    onBargeIn: async token =>
                    {
                        await VoiceRealtimeSessionCommands.SendCancelAndTruncateSafeAsync(session, null, 0, logger, token).ConfigureAwait(false);
                        await SendEventSafeAsync(socket, sendGate, new TalkCancel(), token).ConfigureAwait(false);
                    },
                    sendGate: sendGate,
                    emitInitialListening: false).ConfigureAwait(false);

                await sessionCts.CancelAsync().ConfigureAwait(false);
                try { await outbound.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Realtime voice session failed for conversation {ConversationId}.", conversation.Value);
                await SendEventSafeAsync(socket, sendGate, new TalkError(ex.Message), CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                realtimeClient.Dispose();
                sendGate.Dispose();
            }
        }

        private static async Task<string> BuildInoVoiceInstructionsAsync(
            INeuronProxies? neuronProxies,
            BrainId brain,
            ILogger logger,
            CancellationToken ct)
        {
            const string basePrompt = "You are Ino, the user's personal AI assistant in IntoChat. Respond naturally and concisely in live voice.";
            if (neuronProxies is null || !BrainId.IsValid(brain.Value))
            {
                return basePrompt;
            }

            try
            {
                var snap = await neuronProxies
                    .Get<IModelRegistry>(new NeuronId(brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .ReadRouterAsync(ct)
                    .ConfigureAwait(false);

                var parts = new List<string>(2);
                if (!string.IsNullOrWhiteSpace(snap.ClusterSummary))
                {
                    parts.Add($"Connected hardware: {snap.ClusterSummary}.");
                }

                if (snap.AvailableModes is { Length: > 0 })
                {
                    var modeNames = snap.AvailableModes
                        .Where(static m => m.IsReady)
                        .Select(static m => $"{m.DisplayName} ({m.ModelId})")
                        .Take(6)
                        .ToArray();
                    if (modeNames.Length > 0)
                    {
                        parts.Add($"Available modes: {string.Join(", ", modeNames)}.");
                    }
                }

                return parts.Count == 0 ? basePrompt : $"{basePrompt} {string.Join(" ", parts)}";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Could not enrich voice instructions from ModelRegistry.");
                return basePrompt;
            }
        }

        internal static async Task RunCascadedDuplexAsync(
            WebSocket socket,
            Caller caller,
            ConversationId conversation,
            CascadedVoicePipeline cascaded,
            TimeProvider clock,
            ILogger logger,
            CancellationToken ct)
        {
            var sendGate = new SemaphoreSlim(1, 1);
            using var vadSession = cascaded.Vad.Open(16_000);
            var sttChannel = Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(8)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.DropOldest,
            });

            var audioOut = new WsCallAudioOutput(socket, sendGate);
            var eventSink = new WsCallEventSink(socket, sendGate);
            var transcriptWriter = new WsCallTranscriptWriter(socket, sendGate);
            await using var responder = new CascadedBrainResponder(
                "assistant",
                "Assistant",
                cascaded.OpenChatAsync,
                cascaded.Speak,
                audioOut,
                eventSink,
                transcriptWriter,
                clock: clock,
                logger: logger);

            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var sttWorker = Task.Run(async () =>
            {
                try
                {
                    await foreach (var segment in sttChannel.Reader.ReadAllAsync(sessionCts.Token).ConfigureAwait(false))
                    {
                        using var wav = Pcm16Wav.Wrap(segment.ToArray(), 16_000);
                        var speech = await cascaded.Hear.GetTextAsync(wav, new SpeechToTextOptions(), sessionCts.Token).ConfigureAwait(false);
                        var heard = speech.Text?.Trim();
                        if (string.IsNullOrWhiteSpace(heard)) { continue; }
                        await SendEventSafeAsync(socket, sendGate, new TalkHeard(heard), sessionCts.Token).ConfigureAwait(false);
                        responder.EnqueuePrompt(heard, sessionCts.Token);
                    }
                }
                catch (OperationCanceledException) when (sessionCts.IsCancellationRequested) { }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Cascaded STT worker error for conversation {ConversationId}.", conversation.Value);
                    await SendEventSafeAsync(socket, sendGate, new TalkError(ex.Message), CancellationToken.None).ConfigureAwait(false);
                }
            }, CancellationToken.None);

            try
            {
                await RunFullDuplexLoopAsync(
                    socket,
                    caller,
                    sessionCts.Token,
                    onAudioFrame: async (pcm16, token) =>
                    {
                        var va = vadSession.Push(pcm16);
                        if (va.Speaking && va.SpeakingFor >= BargeInDuration && responder.IsSpeaking)
                        {
                            responder.Interrupt();
                            await SendEventSafeAsync(socket, sendGate, new TalkCancel(), token).ConfigureAwait(false);
                        }

                        if (va.Ended is { Length: > 0 })
                        {
                            foreach (var seg in va.Ended)
                            {
                                if (!seg.IsEmpty) { sttChannel.Writer.TryWrite(seg); }
                            }
                        }
                    },
                    onTextTurn: async (text, token) =>
                    {
                        await SendEventSafeAsync(socket, sendGate, new TalkHeard(text), token).ConfigureAwait(false);
                        responder.EnqueuePrompt(text, sessionCts.Token);
                    },
                    onBargeIn: async token =>
                    {
                        responder.Interrupt();
                        await SendEventSafeAsync(socket, sendGate, new TalkCancel(), token).ConfigureAwait(false);
                    },
                    sendGate: sendGate,
                    emitInitialListening: true).ConfigureAwait(false);
            }
            finally
            {
                sttChannel.Writer.TryComplete();
                await sessionCts.CancelAsync().ConfigureAwait(false);
                try { await sttWorker.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                cascaded.Dispose();
                sendGate.Dispose();
            }
        }

        internal static async Task RunFullDuplexLoopAsync(
            WebSocket socket,
            Caller? caller,
            CancellationToken ct,
            Func<CancellationToken, Task>? onTurnStart = null,
            TalkToolDispatcher? toolDispatcher = null,
            Func<byte[], CancellationToken, Task>? onAudioFrame = null,
            Func<string, CancellationToken, Task>? onTextTurn = null,
            Func<CancellationToken, Task>? onBargeIn = null,
            SemaphoreSlim? sendGate = null,
            bool emitInitialListening = true)
        {
            CancellationTokenSource? activeTurnCts = null;
            var buffer = new byte[8192];

            try
            {
                if (emitInitialListening)
                {
                    await SendEventSafeAsync(socket, sendGate, new TalkState("listening"), ct).ConfigureAwait(false);
                }

                while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var (closed, messageType, payload) = await ReceiveMessageAsync(socket, buffer, ct).ConfigureAwait(false);
                    if (closed) { break; }
                    if (messageType == WebSocketMessageType.Binary)
                    {
                        if (payload.Length >= 2 && onAudioFrame is not null)
                        {
                            await onAudioFrame(payload, ct).ConfigureAwait(false);
                        }
                        continue;
                    }

                    if (messageType != WebSocketMessageType.Text || payload.Length == 0) { continue; }

                    if (!TryReadCommand(payload, out var commandType, out var speaker, out var text))
                    {
                        await SendEventSafeAsync(socket, sendGate, new TalkError("Invalid JSON control frame."), ct).ConfigureAwait(false);
                        continue;
                    }

                    if (string.Equals(commandType, "barge_in", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(commandType, "interrupt", StringComparison.OrdinalIgnoreCase))
                    {
                        CancelActiveTurn(ref activeTurnCts, toolDispatcher);
                        if (onBargeIn is not null) { await onBargeIn(ct).ConfigureAwait(false); }
                        await SendEventSafeAsync(socket, sendGate, new TalkBargeInAck(), ct).ConfigureAwait(false);
                        continue;
                    }

                    if (string.Equals(commandType, "end", StringComparison.OrdinalIgnoreCase))
                    {
                        CancelActiveTurn(ref activeTurnCts, toolDispatcher);
                        if (socket.State == WebSocketState.Open)
                        {
                            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "ended", ct).ConfigureAwait(false);
                        }
                        break;
                    }

                    if (string.Equals(commandType, "tool", StringComparison.OrdinalIgnoreCase))
                    {
                        var isOwner = caller is not null && !GuestSurface.Is(caller)
                            && (string.IsNullOrWhiteSpace(speaker)
                                || string.Equals(speaker, caller.Brain.Value, StringComparison.OrdinalIgnoreCase));
                        if (!isOwner)
                        {
                            await SendEventSafeAsync(
                                socket,
                                sendGate,
                                new TalkError("Private owner memory and brain tools are disabled while multiple people or guests are in the call."),
                                ct).ConfigureAwait(false);
                        }
                        continue;
                    }

                    if (string.Equals(commandType, "text_turn", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(text)
                        && onTextTurn is not null)
                    {
                        await onTextTurn(text.Trim(), ct).ConfigureAwait(false);
                        continue;
                    }

                    if (string.Equals(commandType, "turn", StringComparison.OrdinalIgnoreCase) && onTurnStart is not null)
                    {
                        CancelActiveTurn(ref activeTurnCts, toolDispatcher);
                        activeTurnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        var turnToken = activeTurnCts.Token;
                        _ = Task.Run(() => onTurnStart(turnToken), CancellationToken.None);
                    }
                }
            }
            finally
            {
                CancelActiveTurn(ref activeTurnCts, toolDispatcher);
            }
        }

        internal static void CancelActiveTurn(ref CancellationTokenSource? activeTurnCts, TalkToolDispatcher? toolDispatcher = null)
        {
            var prior = Interlocked.Exchange(ref activeTurnCts, null);
            if (prior is not null)
            {
                try { prior.Cancel(); }
                catch (ObjectDisposedException) { }
                finally { prior.Dispose(); }
            }

            toolDispatcher?.CancelActive();
        }

        internal static Task SendEventAsync(WebSocket socket, TalkEvent evt, CancellationToken ct)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(evt, PluginsMediaJsonContext.Default.TalkEvent);
            return socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }

        private static async Task SendEventSafeAsync(WebSocket socket, SemaphoreSlim? gate, TalkEvent evt, CancellationToken ct)
        {
            if (socket.State != WebSocketState.Open) { return; }
            if (gate is null) { await SendEventAsync(socket, evt, ct).ConfigureAwait(false); return; }
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (socket.State == WebSocketState.Open) { await SendEventAsync(socket, evt, ct).ConfigureAwait(false); }
            }
            finally { gate.Release(); }
        }

        private static async Task SendBinarySafeAsync(WebSocket socket, SemaphoreSlim? gate, byte[] pcm16, CancellationToken ct)
        {
            if (socket.State != WebSocketState.Open || pcm16.Length == 0) { return; }
            if (gate is null) { await socket.SendAsync(pcm16, WebSocketMessageType.Binary, endOfMessage: true, ct).ConfigureAwait(false); return; }
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (socket.State == WebSocketState.Open)
                {
                    await socket.SendAsync(pcm16, WebSocketMessageType.Binary, endOfMessage: true, ct).ConfigureAwait(false);
                }
            }
            finally { gate.Release(); }
        }

        private static async Task<(bool Closed, WebSocketMessageType MessageType, byte[] Payload)> ReceiveMessageAsync(
            WebSocket socket, byte[] buffer, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return (true, WebSocketMessageType.Close, []);
                }

                if (ms.Length + result.Count > MaxMessageBytes)
                {
                    return (true, WebSocketMessageType.Close, []);
                }

                ms.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            return (false, result.MessageType, ms.ToArray());
        }

        private static bool TryReadCommand(byte[] payload, out string? commandType, out string? speaker, out string? text)
        {
            commandType = null;
            speaker = null;
            text = null;
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) { return false; }
                if (doc.RootElement.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String)
                {
                    commandType = typeProp.GetString();
                }
                if (doc.RootElement.TryGetProperty("speaker", out var speakerProp) && speakerProp.ValueKind == JsonValueKind.String)
                {
                    speaker = speakerProp.GetString();
                }
                if (doc.RootElement.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                {
                    text = textProp.GetString();
                }
                return !string.IsNullOrWhiteSpace(commandType);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private sealed class WsCallAudioOutput(WebSocket socket, SemaphoreSlim gate) : ICallAudioOutput
        {
            public Task PublishPcmAsync(byte[] pcm16, CancellationToken ct) => SendBinarySafeAsync(socket, gate, pcm16, ct);
            public void ClearQueue() { }
        }

        private sealed class WsCallEventSink(WebSocket socket, SemaphoreSlim gate) : ICallEventSink
        {
            public Task PublishStateAsync(string state, CancellationToken ct) => SendEventSafeAsync(socket, gate, new TalkState(state), ct);
            public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct) => SendEventSafeAsync(socket, gate, new TalkTool(callId, name, status, label), ct);
            public Task PublishErrorAsync(string message, CancellationToken ct) => SendEventSafeAsync(socket, gate, new TalkError(message), ct);
            public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct) => Task.CompletedTask;
        }

        private sealed class WsCallTranscriptWriter(WebSocket socket, SemaphoreSlim gate) : ICallTranscriptWriter
        {
            private readonly Dictionary<string, int> _emittedByTurn = new(StringComparer.Ordinal);
            private readonly Lock _lock = new();

            public async Task WriteAsync(TranscriptSegment segment, CancellationToken ct)
            {
                if (string.IsNullOrEmpty(segment.Text)) { return; }
                int prev;
                lock (_lock)
                {
                    _emittedByTurn.TryGetValue(segment.SegmentId, out prev);
                    if (segment.Text.Length > prev) { _emittedByTurn[segment.SegmentId] = segment.Text.Length; }
                    if (segment.IsFinal) { _emittedByTurn.Remove(segment.SegmentId); }
                }

                if (segment.Text.Length > prev)
                {
                    await SendEventSafeAsync(socket, gate, new TalkReply(segment.Text[prev..]), ct).ConfigureAwait(false);
                }
            }
        }
    }
}
