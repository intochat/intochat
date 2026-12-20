using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Devices.Runtimes.Ollama;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OllamaSharp.Models;
using OllamaSharp.Models.Exceptions;

namespace IntoChat.OS.Modules.Devices;

public sealed partial class OllamaRuntime
{
    public async Task<IReadOnlyCollection<ModelId>> Loaded(CancellationToken ct)
    {
        var endpoint = Endpoint;
        if (IsKnownUnreachable(endpoint)) { return []; }

        var (client, dispose) = CreateApiClient(endpoint);
        try
        {
            using var timeout = new CancellationTokenSource(MetadataTimeout, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            var running = await client.ListRunningModelsAsync(linked.Token).ConfigureAwait(false);
            return running is null ? [] : [.. running.Where(static m => !string.IsNullOrWhiteSpace(m.Name)).Select(static m => new ModelId(m.Name))];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or OllamaException)
        {
            Warn_reading_loaded_Ollama_models_from(_logger, error, endpoint);
            return [];
        }
        finally
        {
            if (dispose) { client.Dispose(); }
        }
    }

    public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [EnumeratorCancellation] CancellationToken ct)
    {
        var (client, dispose) = CreateApiClient(Endpoint);
        try
        {
            await foreach (var progress in PullAsync(client, id, ct).ConfigureAwait(false))
            {
                if (progress.State is InstallState.Ready or InstallState.Failed or InstallState.Cancelled) { InvalidateCache(); }
                yield return progress;
            }
        }
        finally
        {
            if (dispose) { client.Dispose(); }
            InvalidateCache();
        }
    }

    public async Task Remove(ModelId id, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        using var timeout = new CancellationTokenSource(MetadataTimeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        var (client, dispose) = CreateApiClient(Endpoint);
        try
        {
            await client.DeleteModelAsync(new DeleteModelRequest { Model = id.Value }, linked.Token).ConfigureAwait(false);
        }
        finally
        {
            if (dispose) { client.Dispose(); }
            InvalidateCache();
        }
    }

    public IChatClient Chat(ModelId id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        var numCtx = Math.Clamp(_options.CurrentValue.Ollama.ContextWindowTokens, 4_096, 131_072);
        IChatClient inner = new OllamaApiClient(Endpoint, id.Value);
        return new ChatClientBuilder(inner)
            .Use(static client => new OllamaReasoningStreamFilter(client))
            .ConfigureOptions(options =>
            {
                if (options.RawRepresentationFactory is null)
                {
                    var think = options.Reasoning?.Effort is { } effort
                        ? effort != ReasoningEffort.None
                        : (bool?)null;
                    options.RawRepresentationFactory = _ => new OllamaSharp.Models.Chat.ChatRequest
                    {
                        Think = think,
                        Options = new RequestOptions { NumCtx = numCtx },
                    };
                }
            })
            .Build();
    }

    public IEmbeddingGenerator<string, Embedding<float>>? Embed(ModelId id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        return new OllamaApiClient(Endpoint, id.Value);
    }

    private async Task<ShowModelResponse?> ReadShowAsync(OllamaApiClient client, string modelName, CancellationToken ct)
    {
        try
        {
            using var timeout = new CancellationTokenSource(MetadataTimeout, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            return await client.ShowModelAsync(new ShowModelRequest { Model = modelName }, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or OllamaException)
        {
            Warn_reading_Ollama_model_details_for(_logger, error, modelName);
            return null;
        }
    }
}
