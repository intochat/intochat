#pragma warning disable MEAI001 // Unit tests for CascadedBrainResponder, audio decoding, and InferenceConnectionNeuron.
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Voice;

public sealed class CascadedBrainResponderFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CascadedResponderStreamingBargeInAudioNormalizationToolsAndDgxNodeDiscovery()
    {
        await ASpokenTurnStreamsSentencesIntoSpeakAndTranscript();
        await InterruptDuringPlaybackCancelsChatAndSpeakAndClearsAudioQueue();
        await InterruptFollowedByNewUtteranceRunsTheNewTurn();
        await ToolEventsAreForwardedToCallEventSink();
        SentencesSplitOnTerminators();
        DecodeToMonoPcm16PassesThrough24kAndResamples16kAndWav();
        DecodeToMonoPcm16DecodesOggOpusTo24kPcm16();
        DecodeToMonoPcm16DecodesMp3To24kPcm16();
        DecodeToMonoPcm16RejectsUnsupportedCompressedPayload();
        InferenceNodeModelParsingAndCapabilitiesDiscoverDgxSparkModels();
    }

    private static async Task ASpokenTurnStreamsSentencesIntoSpeakAndTranscript()
    {
        var chat = new HeldChat(["Hi there. ", "How are you?"], holdAfterFirst: false);
        var speak = new StubSpeak();
        var audioOut = new RecordingAudioOutput();
        var events = new RecordingEventSink();
        var transcripts = new RecordingTranscriptWriter();

        await using var responder = new CascadedBrainResponder(
            "agent-ino",
            "Ino",
            (_, _) => Task.FromResult<IChatClient>(chat),
            speak,
            audioOut,
            events,
            transcripts);

        await responder.RespondAsync("hello", Ct);

        Assert.Equal(["Hi there.", "How are you?"], speak.SpokenTexts);
        Assert.Equal(2, audioOut.PublishedChunks.Count);
        Assert.Contains("thinking", events.States);
        Assert.Contains("speaking", events.States);
        Assert.Equal("listening", events.States[^1]);

        var finalSegment = Assert.Single(transcripts.Segments, static s => s.IsFinal);
        Assert.Equal("Hi there. How are you?", finalSegment.Text);
    }

    private static async Task InterruptDuringPlaybackCancelsChatAndSpeakAndClearsAudioQueue()
    {
        var chat = new HeldChat(["One. ", "Two. ", "Three."], holdAfterFirst: true);
        var speak = new StubSpeak();
        var audioOut = new RecordingAudioOutput();
        var events = new RecordingEventSink();

        await using var responder = new CascadedBrainResponder(
            "agent-ino",
            "Ino",
            (_, _) => Task.FromResult<IChatClient>(chat),
            speak,
            audioOut,
            events);

        responder.EnqueuePrompt("tell me a story", Ct);

        await chat.SentFirstSentence.WaitAsync(Ct);
        await speak.CalledOnce.WaitAsync(Ct);

        responder.Interrupt();
        await responder.DisposeAsync();

        Assert.True(chat.Token.IsCancellationRequested);
        Assert.True(audioOut.ClearedCount > 0);
        Assert.Equal(["One."], speak.SpokenTexts);
    }

    private static async Task InterruptFollowedByNewUtteranceRunsTheNewTurn()
    {
        var chat = new HeldChat(["Long first answer. ", "More text."], holdAfterFirst: true);
        var speak = new StubSpeak();
        var audioOut = new RecordingAudioOutput();
        var events = new RecordingEventSink();
        var transcripts = new RecordingTranscriptWriter();

        await using var responder = new CascadedBrainResponder(
            "agent-ino",
            "Ino",
            (_, _) => Task.FromResult<IChatClient>(chat),
            speak,
            audioOut,
            events,
            transcripts);

        responder.EnqueuePrompt("first question", Ct);
        await chat.SentFirstSentence.WaitAsync(Ct);
        await speak.CalledOnce.WaitAsync(Ct);

        responder.Interrupt();
        chat.Release();
        chat.SetHoldAfterFirst(false);

        await responder.RespondAsync("second question", Ct);

        Assert.Equal("second question", chat.LastUserMessage);
        Assert.Contains(transcripts.Segments, static s => s.IsFinal && s.Text == "Long first answer. More text.");
    }

    private static async Task ToolEventsAreForwardedToCallEventSink()
    {
        var speak = new StubSpeak();
        var audioOut = new RecordingAudioOutput();
        var events = new RecordingEventSink();

        await using var responder = new CascadedBrainResponder(
            "agent-ino",
            "Ino",
            (onTool, _) => Task.FromResult<IChatClient>(new ToolEmittingChat(
                onTool,
                [
                    new TalkTool("call_1", "web_search", "running", "Web search"),
                    new TalkTool("call_1", "web_search", "done", "Web search"),
                ],
                "Done.")),
            speak,
            audioOut,
            events);

        await responder.RespondAsync("search news", Ct);

        Assert.Equal(2, events.Tools.Count);
        Assert.Equal(("call_1", "web_search", "running"), (events.Tools[0].CallId, events.Tools[0].Name, events.Tools[0].Status));
        Assert.Equal(("call_1", "web_search", "done"), (events.Tools[1].CallId, events.Tools[1].Name, events.Tools[1].Status));
    }

    private static void SentencesSplitOnTerminators()
    {
        var pending = new StringBuilder("Hi. Yes! And");
        var completed = SentenceChunker.Complete(pending).ToArray();
        Assert.Equal(["Hi.", "Yes!"], completed);
        Assert.Equal("And", pending.ToString());

        var withDecimal = new StringBuilder("Pi is 3.14 roughly. Next\nRest");
        Assert.Equal(["Pi is 3.14 roughly.", "Next"], SentenceChunker.Complete(withDecimal).ToArray());
        Assert.Equal("Rest", withDecimal.ToString());
    }

    private static void DecodeToMonoPcm16PassesThrough24kAndResamples16kAndWav()
    {
        var pcm24 = new byte[] { 0x10, 0x00, 0x20, 0x00, 0x30, 0x00, 0x40, 0x00 };
        var direct = VoiceAudioDecoder.DecodeToMonoPcm16(new DataContent(pcm24, "audio/pcm;rate=24000"), 24_000);
        Assert.Equal(pcm24, direct);

        var pcm16 = new byte[16_000 * 2];
        var resampled = VoiceAudioDecoder.DecodeToMonoPcm16(new DataContent(pcm16, "audio/pcm;rate=16000"), 24_000);
        Assert.Equal(24_000 * 2, resampled.Length);

        var wav16 = Pcm16.Wav(new byte[1_600 * 2], 16_000);
        var fromWav = VoiceAudioDecoder.DecodeToMonoPcm16(new DataContent(wav16, "audio/wav"), 24_000);
        Assert.Equal(2_400 * 2, fromWav.Length);
    }

    private static void DecodeToMonoPcm16DecodesOggOpusTo24kPcm16()
    {
        const int sampleRate = 48_000;
        var inputSamples = new short[sampleRate / 5];
        for (var i = 0; i < inputSamples.Length; i++)
        {
            inputSamples[i] = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / sampleRate) * 12_000);
        }

        byte[] oggBytes;
        using (var ms = new MemoryStream())
        {
            using var encoder = OpusCodecFactory.CreateEncoder(sampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
            var oggOut = new OpusOggWriteStream(encoder, ms);
            oggOut.WriteSamples(inputSamples, 0, inputSamples.Length);
            oggOut.Finish();
            oggBytes = ms.ToArray();
        }

        var pcm24 = VoiceAudioDecoder.DecodeToMonoPcm16(new DataContent(oggBytes, "audio/ogg;codecs=opus"), 24_000);
        Assert.NotEmpty(pcm24);
        Assert.Equal(0, pcm24.Length % 2);
        Assert.InRange(pcm24.Length, 4_000, 14_000);
    }

    private static void DecodeToMonoPcm16DecodesMp3To24kPcm16()
    {
        var frame = new byte[417];
        frame[0] = 0xFF;
        frame[1] = 0xFB;
        frame[2] = 0x90;
        frame[3] = 0xC4;
        var mp3 = new byte[frame.Length * 2];
        Buffer.BlockCopy(frame, 0, mp3, 0, frame.Length);
        Buffer.BlockCopy(frame, 0, mp3, frame.Length, frame.Length);

        var pcm24 = VoiceAudioDecoder.DecodeToMonoPcm16(new DataContent(mp3, "audio/mpeg"), 24_000);
        Assert.NotEmpty(pcm24);
        Assert.Equal(0, pcm24.Length % 2);
    }

    private static void DecodeToMonoPcm16RejectsUnsupportedCompressedPayload()
    {
        var unknown = new byte[] { 0x66, 0x4C, 0x61, 0x43, 0x00, 0x01 };
        Assert.Throws<NotSupportedException>(() =>
            VoiceAudioDecoder.DecodeToMonoPcm16(new DataContent(unknown, "audio/flac"), 24_000));
    }

    private static void InferenceNodeModelParsingAndCapabilitiesDiscoverDgxSparkModels()
    {
        const string vllmModelsJson = """
            {
              "object": "list",
              "data": [
                { "id": "nvidia/llama-3.3-nemotron-super-49b-v1", "owned_by": "nvidia" },
                { "id": "nvidia/nv-embedqa-e5-v5", "owned_by": "nvidia" },
                { "id": "nvidia/parakeet-tdt-0.6b-v2", "owned_by": "nvidia" },
                { "id": "nvidia/magpie-tts-multilingual", "owned_by": "nvidia" }
              ]
            }
            """;

        var discovered = InferenceConnectionNeuron.ParseDiscoveredModels(vllmModelsJson, out var detected);
        Assert.Equal(4, discovered.Length);
        Assert.True(detected.HasFlag(NodeCapabilities.Chat));
        Assert.True(detected.HasFlag(NodeCapabilities.Embeddings));
        Assert.True(detected.HasFlag(NodeCapabilities.Stt));
        Assert.True(detected.HasFlag(NodeCapabilities.Tts));

        var nemotron = discovered[0];
        Assert.True(nemotron.Can.HasFlag(Abilities.Text | Abilities.Tools | Abilities.Reasoning));

        var modelId = IInferenceConnection.ModelIdOf("dgx-spark", nemotron.Id);
        Assert.True(IInferenceConnection.TryParseModelId(modelId.Value, out var connId, out var rawModel));
        Assert.Equal("dgx-spark", connId);
        Assert.Equal("nvidia/llama-3.3-nemotron-super-49b-v1", rawModel);
    }

    private sealed class RecordingAudioOutput : ICallAudioOutput
    {
        public ConcurrentQueue<byte[]> PublishedChunks { get; } = new();
        private int _clearedCount;
        public int ClearedCount => Volatile.Read(ref _clearedCount);

        public Task PublishPcmAsync(byte[] pcm16, CancellationToken ct)
        {
            PublishedChunks.Enqueue(pcm16);
            return Task.CompletedTask;
        }

        public void ClearQueue() => Interlocked.Increment(ref _clearedCount);
    }

    private sealed class RecordingEventSink : ICallEventSink
    {
        private readonly Lock _gate = new();
        private readonly List<string> _states = [];
        private readonly List<(string CallId, string Name, string Status, string? Label)> _tools = [];

        public IReadOnlyList<string> States { get { lock (_gate) { return [.. _states]; } } }
        public IReadOnlyList<(string CallId, string Name, string Status, string? Label)> Tools { get { lock (_gate) { return [.. _tools]; } } }

        public Task PublishStateAsync(string state, CancellationToken ct)
        {
            lock (_gate) { _states.Add(state); }
            return Task.CompletedTask;
        }

        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
        {
            lock (_gate) { _tools.Add((callId, name, status, label)); }
            return Task.CompletedTask;
        }

        public Task PublishErrorAsync(string message, CancellationToken ct) => Task.CompletedTask;
        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class RecordingTranscriptWriter : ICallTranscriptWriter
    {
        private readonly Lock _gate = new();
        private readonly List<TranscriptSegment> _segments = [];

        public IReadOnlyList<TranscriptSegment> Segments { get { lock (_gate) { return [.. _segments]; } } }

        public Task WriteAsync(TranscriptSegment segment, CancellationToken ct)
        {
            lock (_gate) { _segments.Add(segment); }
            return Task.CompletedTask;
        }
    }

    private sealed class HeldChat(string[] chunks, bool holdAfterFirst) : IChatClient
    {
        private readonly TaskCompletionSource _sentFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _hold = holdAfterFirst;

        public string? LastUserMessage { get; private set; }
        public CancellationToken Token { get; private set; }
        public Task SentFirstSentence => _sentFirst.Task;

        public void Release() => _gate.TrySetResult();
        public void SetHoldAfterFirst(bool hold) => Volatile.Write(ref _hold, hold);

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(chunks))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastUserMessage = messages.LastOrDefault(static m => m.Role == ChatRole.User)?.Text;
            Token = cancellationToken;

            for (var i = 0; i < chunks.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunks[i]);
                if (i == 0)
                {
                    _sentFirst.TrySetResult();
                    if (Volatile.Read(ref _hold))
                    {
                        await _gate.Task.WaitAsync(cancellationToken);
                    }
                }
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubSpeak : ITextToSpeechClient
    {
        private readonly TaskCompletionSource _calledOnce = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentQueue<string> _spoken = new();

        public Task CalledOnce => _calledOnce.Task;
        public IReadOnlyList<string> SpokenTexts => [.. _spoken];

        public Task<TextToSpeechResponse> GetAudioAsync(
            string text,
            TextToSpeechOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            _spoken.Enqueue(text);
            _calledOnce.TrySetResult();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new TextToSpeechResponse([new DataContent(new byte[] { 0x01, 0x02 }, "audio/pcm;rate=24000")]));
        }

        public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
            string text,
            TextToSpeechOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var r = await GetAudioAsync(text, options, cancellationToken);
            yield return new TextToSpeechResponseUpdate(r.Contents);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ToolEmittingChat(
        Func<TalkTool, CancellationToken, Task> onTool,
        TalkTool[] tools,
        string reply) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var tool in tools)
            {
                await onTool(tool, cancellationToken);
            }
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
