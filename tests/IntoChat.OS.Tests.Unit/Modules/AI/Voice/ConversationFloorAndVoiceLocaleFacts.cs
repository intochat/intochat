#pragma warning disable MEAI001, OPENAI002
using System.Text;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.AI;
using OpenAI.Realtime;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Voice;

public sealed class ConversationFloorAndVoiceLocaleFacts
{
    [Fact]
    public void VoiceLocalePolicyMapsSettingsToIsoCodesAndDefaultsToEnglish()
    {
        Assert.Equal(("English", "en"), (VoiceLocalePolicy.FromUserSetting(null).DisplayLanguage, VoiceLocalePolicy.FromUserSetting(null).IsoCode));
        Assert.Equal(("English", "en"), (VoiceLocalePolicy.FromUserSetting("English").DisplayLanguage, VoiceLocalePolicy.FromUserSetting("English").IsoCode));
        Assert.Equal(("English", "en"), (VoiceLocalePolicy.FromUserSetting("en-US").DisplayLanguage, VoiceLocalePolicy.FromUserSetting("en-US").IsoCode));
        Assert.Equal(("Ukrainian", "uk"), (VoiceLocalePolicy.FromUserSetting("Ukrainian").DisplayLanguage, VoiceLocalePolicy.FromUserSetting("Ukrainian").IsoCode));
        Assert.Equal(("Spanish", "es"), (VoiceLocalePolicy.FromUserSetting("Español").DisplayLanguage, VoiceLocalePolicy.FromUserSetting("Español").IsoCode));
        Assert.Equal(("Finnish", "fi"), (VoiceLocalePolicy.FromUserSetting("Suomi").DisplayLanguage, VoiceLocalePolicy.FromUserSetting("Suomi").IsoCode));

        var directive = VoiceLocalePolicy.DefaultEnglish.BuildSystemDirective();
        Assert.Contains("English ('en')", directive, StringComparison.Ordinal);
        Assert.Contains("Spanish, Finnish", directive, StringComparison.Ordinal);
    }

    [Fact]
    public void ConversationFloorEpochsDropStaleAudioAndComputePlayedTruncationMs()
    {
        var clock = new FakeFloorClock();
        var floor = new ConversationFloor(clock);

        var epoch1 = floor.CurrentEpoch;
        // 24 kHz mono PCM16 = 48,000 bytes/sec => 48,000 bytes = 1,000 ms
        Assert.True(floor.TryAcceptOutboundAudio(epoch1, "item_42", pcm16ByteCount: 48_000, sampleRate: 24_000, out var first));
        Assert.True(first);
        Assert.True(floor.IsSpeaking);

        // Second chunk (another 1,000 ms queued -> 2,000 ms total queued)
        Assert.True(floor.TryAcceptOutboundAudio(epoch1, "item_42", pcm16ByteCount: 48_000, sampleRate: 24_000, out var second));
        Assert.False(second);

        // User listens for 650 ms, then barges in!
        clock.Advance(TimeSpan.FromMilliseconds(650));
        var barge = floor.BargeIn();

        Assert.Equal(epoch1 + 1, barge.Epoch);
        Assert.Equal(FloorPhase.Listening, barge.Phase);
        Assert.Equal("item_42", barge.InterruptedItemId);
        Assert.Equal(650, barge.TruncateAudioMs);
        Assert.False(floor.IsSpeaking);

        // Stale in-flight chunk from epoch1 is rejected immediately.
        Assert.False(floor.TryAcceptOutboundAudio(epoch1, "item_42", pcm16ByteCount: 4_800, sampleRate: 24_000, out _));
    }

    [Fact]
    public void TruncateInterruptedTranscriptCutsAtWordBoundaryWithEmDash()
    {
        const string full = "Here is the complete quarterly pipeline breakdown from Muncly CRM for your team.";
        var cut = ConversationFloor.TruncateInterruptedTranscript(full, playedAudioMs: 400, totalQueuedAudioMs: 1_200);
        Assert.EndsWith("—", cut, StringComparison.Ordinal);
        Assert.True(cut.Length < full.Length);

        // Sub-80ms blip before audible speech yields empty so ghost text isn't written.
        Assert.Equal(string.Empty, ConversationFloor.TruncateInterruptedTranscript(full, playedAudioMs: 30, totalQueuedAudioMs: 1_200));
        // Full playback yields untampered text.
        Assert.Equal(full, ConversationFloor.TruncateInterruptedTranscript(full, playedAudioMs: 1_200, totalQueuedAudioMs: 1_200));
    }

    [Fact]
    public void SentenceChunkerSplitsFirstOpeningClauseForLowLatencyTts()
    {
        var pending = new StringBuilder("Sure thing, let me check your Muncly CRM pipeline, and then I will summarize.");
        var firstPass = SentenceChunker.Complete(pending, allowFirstClauseSplit: true).ToArray();

        // First clause splits at the comma after >=36 chars, second finishes at period!
        Assert.Equal(
            ["Sure thing, let me check your Muncly CRM pipeline,", "and then I will summarize."],
            firstPass);
        Assert.Equal(0, pending.Length);
    }

    [Fact]
    public void NativeOpenAiRealtimeSessionConfiguresSemanticVadAndPinsSpeechLanguage()
    {
        var talk = new TalkVoice(null, IntoChat.OS.Modules.AI.Models.KnownModels.GptRealtime.Id, RecordsItself: false, InputRate: 24_000, Unavailable: null);
        var meaiOpts = TalkEndpoint.BuildSessionOptions(
            talk,
            voicePersona: "marin",
            instructions: "Speak English.",
            curatedTools: [TalkEndpoint.CreateBrainTurnTool()],
            enableInputTranscription: true,
            speechLanguage: "en");

        var native = NativeOpenAiRealtimeSession.BuildNativeSessionOptions(meaiOpts);
        Assert.Equal("Speak English.", native.Instructions);
        Assert.IsType<RealtimeSemanticVadTurnDetection>(native.AudioOptions.InputAudioOptions.TurnDetection);
        var semanticVad = (RealtimeSemanticVadTurnDetection)native.AudioOptions.InputAudioOptions.TurnDetection;
        Assert.Equal(RealtimeSemanticVadEagernessLevel.Auto, semanticVad.EagernessLevel);
        Assert.True(semanticVad.InterruptResponseEnabled);
        Assert.Equal("en", native.AudioOptions.InputAudioOptions.AudioTranscriptionOptions.Language);
        Assert.Equal("marin", native.AudioOptions.OutputAudioOptions.Voice?.ToString());
        Assert.Single(native.Tools);

        var speechStarted = NativeOpenAiRealtimeSession.MapServerUpdate(new RealtimeServerUpdateInputAudioBufferSpeechStarted());
        Assert.NotNull(speechStarted);
        Assert.Equal(VoiceRealtimeMessageTypes.Interrupted, speechStarted!.Type);
    }

    private sealed class FakeFloorClock : TimeProvider
    {
        private long _ticks = 1_000_000;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan delta) => _ticks += delta.Ticks;
    }
}
