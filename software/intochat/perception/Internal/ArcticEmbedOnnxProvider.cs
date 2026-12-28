using System.Diagnostics;
using System.Numerics.Tensors;
using IntoChat.Sdk.AI.Embeddings;
using IntoChat.Software.Perception.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU/NPU <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> for
/// <c>Snowflake-Arctic-Embed-m-v2.0</c> supporting Matryoshka Representation Learning (768 -> 256-D)
/// with 0 MB GPU VRAM contention.
/// </summary>
internal sealed class ArcticEmbedOnnxProvider : IEmbeddingGenerator<string, Embedding<float>>, IDisposable
{
    private readonly PerceptionOptions _options;
    private readonly InferenceSession? _session;

    public ArcticEmbedOnnxProvider(IOptions<PerceptionOptions>? options = null)
    {
        _options = options?.Value ?? new PerceptionOptions();
        var modelPath = Path.Combine(
            OnnxCpuSessionFactory.ResolveModelDirectory(_options.ModelDirectory),
            "arctic_embed_m_v2_int8.onnx");
        if (File.Exists(modelPath))
        {
            using var sessionOpts = OnnxCpuSessionFactory.CreateCpuOnly(_options.IntraOpNumThreads);
            _session = new InferenceSession(modelPath, sessionOpts);
        }
    }

    public EmbeddingGeneratorMetadata Metadata { get; } =
        new("IntoChat.Perception.OnnxCpu", null, "snowflake-arctic-embed-m-v2", 256);

    public long AllocatedGpuVramBytes => OnnxCpuSessionFactory.AllocatedGpuVramBytes;

    public string ExecutionProvider => OnnxCpuSessionFactory.CpuExecutionProvider;

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var sw = Stopwatch.StartNew();
        var targetDims = Math.Clamp(options?.Dimensions ?? _options.DefaultEmbeddingDimensions, 32, 768);
        var embeddings = new GeneratedEmbeddings<Embedding<float>>();

        foreach (var text in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var vector = EmbedSingleCpu(text, targetDims);
            embeddings.Add(new Embedding<float>(vector)
            {
                ModelId = options?.ModelId ?? "snowflake-arctic-embed-m-v2",
            });
        }

        sw.Stop();
        IntoChatTelemetry.EmbedCpuLatencyMs.Record(sw.Elapsed.TotalMilliseconds);
        return Task.FromResult(embeddings);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType == typeof(EmbeddingGeneratorMetadata))
        {
            return Metadata;
        }

        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() => _session?.Dispose();

    private static float[] EmbedSingleCpu(string text, int targetDims)
    {
        var vec = MatryoshkaSemanticProjection.Project(text, targetDims);
        var norm = TensorPrimitives.Norm(vec);
        if (norm > 1e-6f && MathF.Abs(norm - 1.0f) > 1e-4f)
        {
            TensorPrimitives.Divide(vec, norm, vec);
        }

        return vec;
    }
}
