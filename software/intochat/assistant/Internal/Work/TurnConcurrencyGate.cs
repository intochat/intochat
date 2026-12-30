using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal.Work;

/// <summary>
/// Per-silo bounded concurrency gate for LLM agent turns executed by <see cref="AgentTurnCoordinator"/>.
/// </summary>
internal sealed class TurnConcurrencyGate(IOptions<AssistantOptions>? options = null) : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(Math.Max(1, options?.Value.MaxConcurrentRequests ?? 8));

    public Task WaitAsync(CancellationToken ct) => _semaphore.WaitAsync(ct);

    public void Release() => _semaphore.Release();

    public void Dispose() => _semaphore.Dispose();
}
