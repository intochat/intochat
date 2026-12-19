#pragma warning disable MEAI001
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Xunit;

namespace IntoChat.OS.Tests.Unit.AI.Voice;

public sealed class VoiceBargeInTests
{
    [Fact]
    public void BuildStateEventJson_WithTurnEpoch_EmitsMonotonicEpoch()
    {
        var json = InoLiveKitSessionHost.BuildStateEventJson("speaking", 7);
        Assert.Equal("{\"type\":\"state\",\"state\":\"speaking\",\"turnEpoch\":7}", json);
    }

    [Fact]
    public void CheckVadBargeIn_TriggersAtThresholdAndResetsOnSilence()
    {
        var vad = new StubVoiceActivity(
        [
            new VoiceActivity(Speaking: true, SpeakingFor: TimeSpan.FromMilliseconds(60), Ended: []),
            new VoiceActivity(Speaking: true, SpeakingFor: TimeSpan.FromMilliseconds(110), Ended: []),
            new VoiceActivity(Speaking: true, SpeakingFor: TimeSpan.FromMilliseconds(130), Ended: []),
            new VoiceActivity(Speaking: false, SpeakingFor: TimeSpan.Zero, Ended: []),
            new VoiceActivity(Speaking: true, SpeakingFor: TimeSpan.FromMilliseconds(115), Ended: []),
        ]);

        var triggered = false;
        var threshold = LiveKitAudioBridge.DefaultBargeInDuration;
        var frame = new byte[640];

        Assert.False(LiveKitAudioBridge.CheckVadBargeIn(vad, frame, threshold, ref triggered));
        Assert.True(LiveKitAudioBridge.CheckVadBargeIn(vad, frame, threshold, ref triggered));
        Assert.False(LiveKitAudioBridge.CheckVadBargeIn(vad, frame, threshold, ref triggered)); // already triggered
        Assert.False(LiveKitAudioBridge.CheckVadBargeIn(vad, frame, threshold, ref triggered)); // silence resets
        Assert.True(LiveKitAudioBridge.CheckVadBargeIn(vad, frame, threshold, ref triggered));  // triggers again
    }

    [Fact]
    public async Task CascadedBrainResponder_PacesPcmIn20MsChunks_AndCancelsOnInterrupt()
    {
        var output = new RecordingAudioOutput();
        var events = new RecordingEventSink();
        // 5 chunks of 20ms PCM16 at 24kHz = 5 * 1920 = 9600 bytes
        var rawPcm = new byte[CascadedBrainResponder.PcmChunkBytes * 5];
        var tts = new StubTtsClient(rawPcm);
        var chat = new StubChatClient("Hello there.");

        await using var responder = new CascadedBrainResponder(
            agentIdentity: "agent-ino",
            agentDisplayName: "Ino",
            openChatAsync: (_, _) => Task.FromResult<IChatClient>(chat),
            speak: tts,
            audioOutput: output,
            eventSink: events);

        // Interrupt after the 2nd chunk is published.
        output.OnChunkPublished = count =>
        {
            if (count == 2)
            {
                responder.Interrupt();
            }
        };

        await responder.RespondAsync("Hi", CancellationToken.None);

        Assert.True(output.Chunks.Count >= 2 && output.Chunks.Count < 5,
            $"Expected cancellation mid-stream between 2 and 4 chunks, got {output.Chunks.Count}.");
        Assert.All(output.Chunks, c => Assert.Equal(CascadedBrainResponder.PcmChunkBytes, c.Length));
        Assert.True(output.ClearQueueCount >= 1);
    }

    private sealed class StubVoiceActivity(VoiceActivity[] sequence) : IVoiceActivity
    {
        private int _index;

        public VoiceActivity Push(ReadOnlySpan<byte> pcm16)
            => _index < sequence.Length ? sequence[_index++] : new VoiceActivity(false, TimeSpan.Zero, []);

        public void Dispose() { }
    }

    private sealed class RecordingAudioOutput : ICallAudioOutput
    {
        public List<byte[]> Chunks { get; } = [];
        public int ClearQueueCount { get; private set; }
        public Action<int>? OnChunkPublished { get; set; }

        public Task PublishPcmAsync(byte[] pcm16, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Chunks.Add(pcm16);
            OnChunkPublished?.Invoke(Chunks.Count);
            return Task.CompletedTask;
        }

        public void ClearQueue() => ClearQueueCount++;
    }

    private sealed class RecordingEventSink : ICallEventSink
    {
        public List<string> States { get; } = [];

        public Task PublishStateAsync(string state, CancellationToken ct)
        {
            States.Add(state);
            return Task.CompletedTask;
        }

        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
            => Task.CompletedTask;

        public Task PublishErrorAsync(string message, CancellationToken ct)
            => Task.CompletedTask;

        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct)
            => Task.CompletedTask;
    }

    private sealed class StubTtsClient(byte[] pcm) : ITextToSpeechClient
    {
        public Task<TextToSpeechResponse> GetAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new TextToSpeechResponse([new DataContent(pcm, "audio/pcm;rate=24000")]));

        public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
            string text,
            TextToSpeechOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubChatClient(string reply) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
