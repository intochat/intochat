#pragma warning disable MEAI001 // Unit test of the per-track speech-to-text transcriber.
using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class ParticipantSpeechTranscriberFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task InterimsAndTheFinalShareOneTurnIdAndOnlyTheFinalIsRecorded()
    {
        var stt = new CountingSpeechToTextClient();
        var voices = new FakeVoices(stt);
        var callRecord = new CallRecord();
        var utterances = new List<ParticipantUtterance>();

        var transcriber = new ParticipantSpeechTranscriber(
            brainId: "owner",
            participantIdentity: "alice",
            participantName: "Alice",
            sampleRate: 24_000,
            voices,
            callRecord,
            NullLogger<ParticipantSpeechTranscriber>.Instance,
            onUtteranceAsync: (utterance, _) =>
            {
                lock (utterances) { utterances.Add(utterance); }
                return Task.CompletedTask;
            });

        var speech = SpeechFrame(2_000);
        for (var i = 0; i < 260; i++)
        {
            await transcriber.ProcessFrameAsync(speech, Ct);
        }

        var silence = new byte[480];
        for (var i = 0; i < 40; i++)
        {
            await transcriber.ProcessFrameAsync(silence, Ct);
        }

        await transcriber.FlushUtteranceAsync(Ct);

        ParticipantUtterance[] captured;
        lock (utterances) { captured = [.. utterances]; }

        Assert.True(captured.Length >= 3, $"expected interims and a final, got {captured.Length}");
        Assert.Equal(string.Empty, captured[0].Text);
        Assert.All(captured.Skip(1), u => Assert.False(string.IsNullOrWhiteSpace(u.Text)));
        Assert.All(captured, u => Assert.Equal(captured[0].TurnId, u.TurnId));
        Assert.Equal(captured.Length - 1, captured.Count(u => !u.IsFinal));
        Assert.True(captured[^1].IsFinal);

        // The STT client is opened once per utterance, not once per interim call.
        Assert.Equal(1, voices.HearCalls);
        Assert.Equal(1, callRecord.LineCount);
    }

    private static byte[] SpeechFrame(short amplitude)
    {
        var frame = new byte[480];
        for (var i = 0; i + 1 < frame.Length; i += 2)
        {
            frame[i] = (byte)(amplitude & 0xFF);
            frame[i + 1] = (byte)((amplitude >> 8) & 0xFF);
        }

        return frame;
    }

    private sealed class FakeVoices(ISpeechToTextClient stt) : IVoiceClients
    {
        public int HearCalls { get; private set; }

        public Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
        {
            HearCalls++;
            return Task.FromResult(new Voice<ISpeechToTextClient>(stt, null, null));
        }

        public Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
            => throw new NotSupportedException();
    }

    private sealed class CountingSpeechToTextClient : ISpeechToTextClient
    {
        private int _calls;

        public Task<SpeechToTextResponse> GetTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new SpeechToTextResponse($"part-{Interlocked.Increment(ref _calls)}"));

        public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
