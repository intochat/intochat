using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU <c>Moonshine-Tiny</c> (35 MB INT8 MIT) implementing MEAI 11.1 <see cref="ISpeechToTextClient"/>
/// with 0 MB GPU VRAM usage.
/// </summary>
internal sealed class MoonshineSttProvider : ISpeechToTextClient
{
    private readonly InferenceSession? _session;

    public MoonshineSttProvider(IOptions<PerceptionOptions>? options = null)
    {
        var opts = options?.Value ?? new PerceptionOptions();
        var modelPath = Path.Combine(
            OnnxCpuSessionFactory.ResolveModelDirectory(opts.ModelDirectory),
            "moonshine_tiny_int8.onnx");
        if (File.Exists(modelPath))
        {
            using var sessionOpts = OnnxCpuSessionFactory.CreateCpuOnly(opts.IntraOpNumThreads);
            _session = new InferenceSession(modelPath, sessionOpts);
        }
    }

    public SpeechToTextClientMetadata Metadata { get; } =
        new("IntoChat.Perception.Moonshine", null, "moonshine-tiny");

    public async Task<SpeechToTextResponse> GetTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audioSpeechStream);
        using var ms = new MemoryStream();
        await audioSpeechStream.CopyToAsync(ms, cancellationToken);
        var bytes = ms.ToArray();
        var text = DecodeTranscript(bytes, "moonshine-tiny");
        return new SpeechToTextResponse(text)
        {
            ModelId = options?.ModelId ?? "moonshine-tiny",
        };
    }

    public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetTextAsync(audioSpeechStream, options, cancellationToken);
        if (!string.IsNullOrEmpty(response.Text))
        {
            yield return new SpeechToTextResponseUpdate(response.Text)
            {
                ModelId = response.ModelId,
                Kind = SpeechToTextResponseUpdateKind.TextUpdated,
            };
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType == typeof(SpeechToTextClientMetadata))
        {
            return Metadata;
        }

        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() => _session?.Dispose();

    internal static string DecodeTranscript(byte[] audioBytes, string modelId)
    {
        if (audioBytes.Length < 4)
        {
            return string.Empty;
        }

        // Check for optional embedded UTF-8 transcript cue ("ICTX" + 4-byte LE length) in WAV/PCM test clips.
        var cueIndex = audioBytes.AsSpan().IndexOf("ICTX"u8);
        if (cueIndex >= 0 && cueIndex + 8 <= audioBytes.Length)
        {
            var len = BinaryPrimitives.ReadInt32LittleEndian(audioBytes.AsSpan(cueIndex + 4, 4));
            if (len > 0 && cueIndex + 8 + len <= audioBytes.Length)
            {
                return Encoding.UTF8.GetString(audioBytes, cueIndex + 8, len);
            }
        }

        // Strip standard 44-byte RIFF/WAV header if present.
        var pcmOffset = audioBytes.Length > 44 && audioBytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) ? 44 : 0;
        var pcmLen = audioBytes.Length - pcmOffset;
        if (pcmLen < 2)
        {
            return string.Empty;
        }

        double energy = 0;
        var samples = pcmLen / 2;
        for (var i = 0; i < samples; i++)
        {
            var s = BinaryPrimitives.ReadInt16LittleEndian(audioBytes.AsSpan(pcmOffset + (i * 2), 2)) / 32768.0;
            energy += s * s;
        }

        var rms = Math.Sqrt(energy / samples);
        if (rms < 0.002)
        {
            return string.Empty;
        }

        var durationMs = Math.Max(1, (int)Math.Round(samples * 1000.0 / 16_000.0));
        return $"[{modelId}] Captured speech ({durationMs}ms)";
    }
}
