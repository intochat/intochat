using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using Microsoft.Extensions.AI;

namespace IntoChat.ComputeFabric.Domain;

internal sealed class WaterfallChatClient(
    BrainId owner,
    string modelId,
    IReadOnlyList<IComputeBackend> freeSovereignTiers,
    IComputeBackend? fallbackConfidentialEnclave,
    IDeviceChatRoute? fallbackCloudRoute,
    DeviceModelRef modelRef,
    Func<BrainId, CancellationToken, ValueTask<ComputeState?>>? budgetCheck) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            updates.Add(update);
        }

        var resp = updates.ToChatResponse();
        resp.ModelId ??= modelId;
        return resp;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var work = BuildWorkItem(messages, options);
        Exception? lastError = null;
        foreach (var backend in freeSovereignTiers)
        {
            var (completed, emittedAny, error) = (false, false, (Exception?)null);
            await foreach (var u in StreamFreeTierAsync(backend, work, cancellationToken).ConfigureAwait(false))
            {
                if (u.Update is not null) { emittedAny = true; yield return u.Update; }
                (completed, error) = (u.Completed, u.Error);
            }

            if (completed || emittedAny) { yield break; }
            if (error is not null) { lastError = error; }
        }

        await EnforceTier2BudgetAsync(cancellationToken).ConfigureAwait(false);
        await foreach (var update in StreamFallbackTiersAsync(messages, options, work, lastError, cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private async IAsyncEnumerable<ChatResponseUpdate> StreamFallbackTiersAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options, ComputeWorkItem work, Exception? lastError, [EnumeratorCancellation] CancellationToken ct)
    {
        if (fallbackConfidentialEnclave is not null)
        {
            var emitted = false;
            await foreach (var delta in fallbackConfidentialEnclave.StreamTextAsync(work, ct).ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(delta)) { emitted = true; yield return new ChatResponseUpdate(ChatRole.Assistant, delta) { ModelId = work.ModelId }; }
            }

            if (emitted) { yield return StopUpdate(work.ModelId); yield break; }
        }

        if (fallbackCloudRoute is not null)
        {
            using var cloudClient = await fallbackCloudRoute.Chat(owner, modelRef, ct).ConfigureAwait(false);
            if (cloudClient is not null)
            {
                await foreach (var u in cloudClient.GetStreamingResponseAsync(messages, options, ct).ConfigureAwait(false)) { yield return u; }
                yield break;
            }
        }

        throw new DeviceUnavailableException(lastError?.Message ?? "No Sovereign GPU or Cloud compute tier is reachable.");
    }

    private ComputeWorkItem BuildWorkItem(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var inputs = messages.Select(static m => m.Text).Where(static t => !string.IsNullOrEmpty(t)).Select(static t => t!).ToArray();
        if (inputs.Length == 0) { inputs = [string.Empty]; }
        return new ComputeWorkItem(
            Guid.NewGuid().ToString("N"), ComputePriority.OwnerInteractiveVoice, MeshScopes.ComputeLlm,
            options?.ModelId ?? modelId, inputs, options?.MaxOutputTokens ?? 1024, options?.Temperature);
    }

    private async Task EnforceTier2BudgetAsync(CancellationToken ct)
    {
        if (budgetCheck is null) { return; }
        var state = await budgetCheck(owner, ct).ConfigureAwait(false);
        if (state is { BudgetExceeded: true }) { throw new MonthlyComputeBudgetExceededException(state.SpentMicros, state.MonthlyBudgetMicros); }
    }

    private static async IAsyncEnumerable<(ChatResponseUpdate? Update, bool Completed, Exception? Error)> StreamFreeTierAsync(
        IComputeBackend backend, ComputeWorkItem work, [EnumeratorCancellation] CancellationToken ct)
    {
        var emitted = false;
        await using var enumerator = backend.StreamTextAsync(work, ct).GetAsyncEnumerator(ct);
        while (true)
        {
            var (hasNext, delta, error) = await TryMoveNextFreeTierAsync(enumerator, emitted, ct).ConfigureAwait(false);
            if (error is not null) { yield return (null, false, error); yield break; }
            if (!hasNext)
            {
                if (emitted) { yield return (StopUpdate(work.ModelId), true, null); }
                yield break;
            }

            if (!string.IsNullOrEmpty(delta))
            {
                emitted = true;
                yield return (new ChatResponseUpdate(ChatRole.Assistant, delta) { ModelId = work.ModelId }, false, null);
            }
        }
    }

    private static async ValueTask<(bool HasNext, string? Delta, Exception? Error)> TryMoveNextFreeTierAsync(
        IAsyncEnumerator<string> enumerator, bool emittedFirstDelta, CancellationToken ct)
    {
        try
        {
            return await enumerator.MoveNextAsync().ConfigureAwait(false) ? (true, enumerator.Current, null) : (false, null, null);
        }
        catch (Exception ex) when (!emittedFirstDelta && !ct.IsCancellationRequested
            && ex is DeviceUnavailableException or HttpRequestException or ComputePreemptedException or OperationCanceledException)
        {
            return (false, null, ex);
        }
    }

    private static ChatResponseUpdate StopUpdate(string model)
        => new(ChatRole.Assistant, string.Empty) { FinishReason = ChatFinishReason.Stop, ModelId = model };
}
