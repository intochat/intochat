using System.Diagnostics;
using System.Numerics.Tensors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software.Perception.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU/NPU <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> for
/// <c>Snowflake-Arctic-Embed-m-v2.0</c> (and BERT/SentencePiece ONNX embedding models)
/// supporting Matryoshka Representation Learning (768 -&gt; 256-D) with 0 MB GPU VRAM contention.
/// Uses <see cref="Microsoft.ML.Tokenizers"/> for real offline tokenization and returns an honest
/// zero vector when model weights or tokenizer files are not yet hydrated on disk.
/// </summary>
internal sealed class ArcticEmbedOnnxProvider : IEmbeddingGenerator<string, Embedding<float>>, IDisposable
{
    private const int MaxSequenceLength = 512;
    private readonly PerceptionOptions _options;
    private readonly InferenceSession? _session;
    private readonly Tokenizer? _tokenizer;
    private readonly Func<string, float[]>? _testRawEncoder;

    public ArcticEmbedOnnxProvider(
        SovereignHome home,
        IOptions<PerceptionOptions>? options = null,
        Func<string, float[]>? testRawEncoder = null)
    {
        _options = options?.Value ?? new PerceptionOptions();
        _testRawEncoder = testRawEncoder;
        if (_testRawEncoder is null)
        {
            var modelDir = OnnxCpuSessionFactory.ResolveModelDirectory(_options.ModelDirectory, home);
            var modelPath = Path.Combine(modelDir, "arctic_embed_m_v2_int8.onnx");
            if (File.Exists(modelPath))
            {
                using var sessionOpts = OnnxCpuSessionFactory.CreateCpuOnly(_options.IntraOpNumThreads);
                _session = new InferenceSession(modelPath, sessionOpts);
                _tokenizer = TryLoadTokenizer(modelDir);
            }
        }
    }

    public bool IsRealModelLoaded => _session is not null && _tokenizer is not null;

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

    private float[] EmbedSingleCpu(string text, int targetDims)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new float[targetDims];
        }

        if (_testRawEncoder is not null)
        {
            var raw = _testRawEncoder(text);
            var sliced = new float[targetDims];
            var copyLen = Math.Min(raw.Length, targetDims);
            raw.AsSpan(0, copyLen).CopyTo(sliced);
            var testNorm = TensorPrimitives.Norm(sliced);
            if (testNorm > 1e-6f)
            {
                TensorPrimitives.Divide(sliced, testNorm, sliced);
            }

            return sliced;
        }

        if (_session is null || _tokenizer is null)
        {
            // Honest zero-vector fallback when ONNX model or tokenizer is not hydrated.
            return new float[targetDims];
        }

        var ids = _tokenizer.EncodeToIds(text, MaxSequenceLength, out _, out _);
        if (ids.Count == 0)
        {
            return new float[targetDims];
        }

        var seqLen = ids.Count;
        var inputIds = new DenseTensor<long>([1, seqLen]);
        var attentionMask = new DenseTensor<long>([1, seqLen]);
        for (var i = 0; i < seqLen; i++)
        {
            inputIds[0, i] = ids[i];
            attentionMask[0, i] = 1L;
        }

        var inputs = new List<NamedOnnxValue>(3)
        {
            NamedOnnxValue.CreateFromTensor("input_ids", inputIds),
            NamedOnnxValue.CreateFromTensor("attention_mask", attentionMask),
        };

        if (_session.InputMetadata.ContainsKey("token_type_ids"))
        {
            var tokenTypeIds = new DenseTensor<long>([1, seqLen]);
            inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", tokenTypeIds));
        }

        using var results = _session.Run(inputs);
        var output = results.FirstOrDefault()?.AsTensor<float>();
        if (output is null)
        {
            return new float[targetDims];
        }

        var dims = output.Dimensions;
        var vec = new float[targetDims];
        if (dims.Length == 2)
        {
            var hidden = Math.Min(dims[1], targetDims);
            for (var d = 0; d < hidden; d++)
            {
                vec[d] = output[0, d];
            }
        }
        else if (dims.Length == 3)
        {
            var tokens = Math.Min(dims[1], seqLen);
            var hidden = Math.Min(dims[2], targetDims);
            for (var t = 0; t < tokens; t++)
            {
                for (var d = 0; d < hidden; d++)
                {
                    vec[d] += output[0, t, d];
                }
            }

            if (tokens > 0)
            {
                var inv = 1.0f / tokens;
                for (var d = 0; d < hidden; d++)
                {
                    vec[d] *= inv;
                }
            }
        }

        var norm = TensorPrimitives.Norm(vec);
        if (norm > 1e-6f)
        {
            TensorPrimitives.Divide(vec, norm, vec);
        }

        return vec;
    }

    private static Tokenizer? TryLoadTokenizer(string modelDir)
    {
        var spModel = Path.Combine(modelDir, "tokenizer.model");
        if (!File.Exists(spModel))
        {
            spModel = Path.Combine(modelDir, "sentencepiece.bpe.model");
        }

        if (File.Exists(spModel))
        {
            using var stream = File.OpenRead(spModel);
            return SentencePieceTokenizer.Create(stream);
        }

        var vocabTxt = Path.Combine(modelDir, "vocab.txt");
        if (File.Exists(vocabTxt))
        {
            return BertTokenizer.Create(vocabTxt);
        }

        return null;
    }
}
