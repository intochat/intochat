using System.ClientModel;
using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Runtimes.FoundryLocal;
using Microsoft.Extensions.AI;
using OpenAI;

namespace IntoChat.OS.Modules.Devices;

internal sealed class DeferredFoundryChatClient(FoundryLocalHost host, ModelId modelId) : IChatClient
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChatClient? _inner;

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var client = await EnsureClientAsync(cancellationToken).ConfigureAwait(false);
        return await client.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var client = await EnsureClientAsync(cancellationToken).ConfigureAwait(false);
        await foreach (var update in client.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : _inner?.GetService(serviceType, serviceKey);

    public void Dispose()
    {
        _inner?.Dispose();
        _gate.Dispose();
    }

    private async Task<IChatClient> EnsureClientAsync(CancellationToken ct)
    {
        if (_inner is { } ready) { return ready; }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_inner is { } loaded) { return loaded; }

            var endpoint = await host.EnsureWebServiceAsync(ct).ConfigureAwait(false);
            var created = new OpenAIClient(new ApiKeyCredential("foundry-local"), new OpenAIClientOptions { Endpoint = endpoint })
                .GetChatClient(modelId.Value)
                .AsIChatClient();
            _inner = created;
            return created;
        }
        finally
        {
            _gate.Release();
        }
    }
}

internal sealed class FoundrySpeechToTextClient(FoundryLocalHost host, ModelId modelId) : ISpeechToTextClient, IAsyncDisposable
{
    private readonly SpeechToTextClientMetadata _metadata = new("foundry-local", null, modelId.Value);

    public async Task<SpeechToTextResponse> GetTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audioSpeechStream);
        string? tempPath = null;
        var filePath = TryGetExistingFilePath(options);
        if (filePath is null)
        {
            tempPath = Path.Combine(Path.GetTempPath(), $"fl_hear_{Guid.NewGuid():N}.wav");
            await using (var file = File.Create(tempPath))
            {
                await audioSpeechStream.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }
            filePath = tempPath;
        }

        try
        {
            var targetModel = !string.IsNullOrWhiteSpace(options?.ModelId) ? options.ModelId : modelId.Value;
            var text = await host.TranscribeFileAsync(targetModel, filePath, cancellationToken).ConfigureAwait(false);
            return new SpeechToTextResponse(text) { ModelId = targetModel };
        }
        finally
        {
            if (tempPath is not null && File.Exists(tempPath)) { File.Delete(tempPath); }
        }
    }

    public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetTextAsync(audioSpeechStream, options, cancellationToken).ConfigureAwait(false);
        yield return new SpeechToTextResponseUpdate(response.Text) { ModelId = response.ModelId };
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is not null) { return null; }
        if (serviceType == typeof(SpeechToTextClientMetadata)) { return _metadata; }
        return serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() { }

    public ValueTask DisposeAsync()
        => new(host.UnloadAsync(modelId.Value, CancellationToken.None));

    private static string? TryGetExistingFilePath(SpeechToTextOptions? options)
        => options?.AdditionalProperties is { } props
            && props.TryGetValue("filePath", out var raw)
            && raw is string path
            && !string.IsNullOrWhiteSpace(path)
            && File.Exists(path)
            ? path
            : null;
}
