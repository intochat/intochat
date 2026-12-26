using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Infrastructure.Voice
{
    internal sealed record ConversationToolEvent(string Id, string Name, string Status, string? Label = null);

    internal sealed class ConversationChatClient(
        ChatThreadHandle conversation,
        object? brain = null,
        Func<ConversationToolEvent, CancellationToken, Task>? onTool = null) : IChatClient
    {
        public const string SystemInstructionMetadataKey = "intochat.system_instruction";
        public const string VoiceTurnMetadataKey = "intochat.voice_turn";
        public const string SuppressUserTranscriptMetadataKey = "intochat.suppress_user_transcript";

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            _ = brain;
            _ = onTool;
            _ = options;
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
            var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(response.Text))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}

namespace IntoChat.Software.Calls.Infrastructure.Voice
{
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
}
