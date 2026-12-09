#pragma warning disable MEAI001 // Unit test for the speech-to-text readiness probe.
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class VoiceReadinessFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadinessReportsAnUnreachableSpeechToTextEndpointByName()
    {
        var handler = new StartCallHandler(
            new Voices(new ThrowingSpeechToTextClient("404 deployment not found")),
            new TalkTicketStore(TimeProvider.System),
            new ConfigurationBuilder().Build());

        var readiness = await handler.GetReadinessAsync("owner", Ct);

        Assert.True(readiness.DictationReady);
        Assert.False(readiness.DictationReachable);
        Assert.Contains("404", readiness.DictationError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadinessReportsAReachableSpeechToTextEndpoint()
    {
        var handler = new StartCallHandler(
            new Voices(new SilentSpeechToTextClient()),
            new TalkTicketStore(TimeProvider.System),
            new ConfigurationBuilder().Build());

        var readiness = await handler.GetReadinessAsync("owner", Ct);

        Assert.True(readiness.DictationReady);
        Assert.True(readiness.DictationReachable);
        Assert.Null(readiness.DictationError);
    }

    private sealed class Voices(ISpeechToTextClient stt) : IVoiceClients
    {
        public Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
            => Task.FromResult(new Voice<ISpeechToTextClient>(stt, null, null));

        public Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
            => Task.FromResult(new Voice<ITextToSpeechClient>(null, null, "no speak model"));

        public Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
            => Task.FromResult(new TalkVoice(null, null, RecordsItself: true, InputRate: 16_000, Unavailable: null));
    }

    private sealed class SilentSpeechToTextClient : ISpeechToTextClient
    {
        public Task<SpeechToTextResponse> GetTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new SpeechToTextResponse(string.Empty));

        public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class ThrowingSpeechToTextClient(string message) : ISpeechToTextClient
    {
        public Task<SpeechToTextResponse> GetTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            CancellationToken cancellationToken = default)
            => throw new HttpRequestException(message);

        public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
