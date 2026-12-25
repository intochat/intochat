using System.Runtime.CompilerServices;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Agents;

public sealed class CliSubscriptionChatClient : IChatClient
{
    private readonly AiProvider _provider;
    private readonly string _defaultModelId;
    private readonly CliToolDiscovery _discovery;
    private readonly ICliProcessRunner _runner;
    private readonly ChatClientMetadata _metadata;

    public CliSubscriptionChatClient(
        AiProvider provider,
        string defaultModelId,
        CliToolDiscovery? discovery = null,
        ICliProcessRunner? runner = null)
    {
        if (!CliToolDiscovery.IsCliProvider(provider))
        {
            throw new ArgumentOutOfRangeException(nameof(provider), provider, "Provider is not a CLI subscription provider.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultModelId);
        _provider = provider;
        _defaultModelId = defaultModelId;
        _discovery = discovery ?? new CliToolDiscovery();
        _runner = runner ?? new SystemCliProcessRunner();
        _metadata = new ChatClientMetadata(provider.ToString(), defaultModelId: defaultModelId);
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var request = BuildRequest(messages, options);
        var emittedAny = false;
        await using var enumerator = _runner.StreamAsync(request, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            string chunk;
            try
            {
                if (!await enumerator.MoveNextAsync()) { break; }
                chunk = enumerator.Current;
            }
            catch (CliProcessFailedException ex) when (!emittedAny)
            {
                throw new DeviceUnavailableException($"{_provider} CLI failed before output: {ex.Message}");
            }

            if (string.IsNullOrEmpty(chunk)) { continue; }
            emittedAny = true;
            yield return new ChatResponseUpdate(ChatRole.Assistant, chunk) { ModelId = request.ModelId };
        }
    }

    private CliProcessRequest BuildRequest(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var status = _discovery.Probe(_provider);
        if (!status.IsInstalled)
        {
            throw new DeviceUnavailableException($"{_provider} CLI ({status.BinaryName}) is not installed on PATH.");
        }

        var messageList = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var prompt = AntigravityPromptEnvelope.Build(messageList, options, isWarmContinuation: false, previouslySentTools: null);
        var modelId = string.IsNullOrWhiteSpace(options?.ModelId) ? _defaultModelId : options.ModelId;
        return new CliProcessRequest(_provider, modelId, prompt, status.ExecutablePath);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType == typeof(ChatClientMetadata) ? _metadata
            : serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}
