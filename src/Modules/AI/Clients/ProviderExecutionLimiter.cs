using System.Runtime.CompilerServices;
using System.Threading.RateLimiting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Timeout;

namespace IntoChat.OS.Modules.AI;

internal sealed class ProviderExecutionLimiter : IDisposable
{
    private readonly ConcurrencyLimiter? _limiter;
    private readonly ResiliencePipeline _pipeline;
    private readonly AIHostingOptions _limits;

    public ProviderExecutionLimiter(IOptions<AIOptions> options, TimeProvider? clock = null)
    {
        _limits = options.Value.Hosting;
        if (_limits.MaxConcurrentRequests is < 1 or > 1024 || _limits.MaxExecutionSeconds is < 1 or > 3600 || _limits.MaxOutputTokens is < 1 or > 1_000_000)
        {
            throw new InvalidOperationException("Provider execution limits must be positive and bounded.");
        }

        var builder = new ResiliencePipelineBuilder { TimeProvider = clock ?? TimeProvider.System };
        if (_limits.MaxConcurrentRequests is { } concurrency)
        {
            _limiter = new ConcurrencyLimiter(new ConcurrencyLimiterOptions { PermitLimit = concurrency, QueueLimit = 0, QueueProcessingOrder = QueueProcessingOrder.OldestFirst });
        }

        if (_limits.MaxExecutionSeconds is { } seconds) { builder.AddTimeout(new TimeoutStrategyOptions { Timeout = TimeSpan.FromSeconds(seconds) }); }
        _pipeline = builder.Build();
    }

    internal async ValueTask<T> ExecuteAsync<T>(Func<CancellationToken, ValueTask<T>> action, CancellationToken ct)
    {
        if (_limiter is not null)
        {
            using var lease = await _limiter.AcquireAsync(1, ct).ConfigureAwait(false);
            if (!lease.IsAcquired)
            {
                throw new InvalidOperationException("Provider concurrency limit reached.");
            }

            return await _pipeline.ExecuteAsync(static (state, token) => state.action(token), (action, 0), ct).ConfigureAwait(false);
        }

        return await _pipeline.ExecuteAsync(static (state, token) => state.action(token), (action, 0), ct).ConfigureAwait(false);
    }

    internal ChatOptions? Bound(ChatOptions? options)
    {
        if (_limits.MaxOutputTokens is not { } maximum) { return options; }
        if (options?.MaxOutputTokens > maximum) { throw new InvalidOperationException("Provider output limit exceeded."); }
        var bounded = options?.Clone() ?? new ChatOptions();
        bounded.MaxOutputTokens ??= maximum;
        return bounded;
    }

    public void Dispose() => _limiter?.Dispose();
}

internal sealed class LimitedChatClient(IChatClient inner, ProviderExecutionLimiter limiter) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var bounded = limiter.Bound(options);
        return await limiter.ExecuteAsync(
            ct => new ValueTask<ChatResponse>(base.GetResponseAsync(messages, bounded, ct)),
            cancellationToken).ConfigureAwait(false);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var bounded = limiter.Bound(options);
        var stream = await limiter.ExecuteAsync(
            ct => ValueTask.FromResult(base.GetStreamingResponseAsync(messages, bounded, ct)),
            cancellationToken).ConfigureAwait(false);
        await foreach (var update in stream.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }
}

internal sealed class LimitedEmbeddingGenerator(IEmbeddingGenerator<string, Embedding<float>> inner, ProviderExecutionLimiter limiter)
    : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
{
    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
        => await limiter.ExecuteAsync(
            ct => new ValueTask<GeneratedEmbeddings<Embedding<float>>>(base.GenerateAsync(values, options, ct)),
            cancellationToken).ConfigureAwait(false);
}
