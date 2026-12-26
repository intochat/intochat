using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Presentation;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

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
