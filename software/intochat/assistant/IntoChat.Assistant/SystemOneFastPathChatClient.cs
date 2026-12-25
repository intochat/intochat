using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace IntoChat.Assistant;

public sealed class SystemOneFastPathChatClient : DelegatingChatClient
{
    private readonly CognitivePreflightResult _preflight;
    private readonly bool _enableFastPath;

    public SystemOneFastPathChatClient(
        IChatClient innerClient,
        CognitivePreflightResult preflight,
        bool enableFastPath = true)
        : base(innerClient)
    {
        _preflight = preflight ?? throw new ArgumentNullException(nameof(preflight));
        _enableFastPath = enableFastPath;
    }

    public bool UsedSystemOneFastPath { get; private set; }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (_enableFastPath && _preflight.CanUseSystemOneFastPath && _preflight.FastPathReply is not null)
        {
            UsedSystemOneFastPath = true;
            var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, _preflight.FastPathReply))
            {
                ModelId = $"gi-system1:{_preflight.FastPathRoute}",
            };
            return Task.FromResult(response);
        }

        UsedSystemOneFastPath = false;
        return base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (_enableFastPath && _preflight.CanUseSystemOneFastPath && _preflight.FastPathReply is not null)
        {
            UsedSystemOneFastPath = true;
            yield return new ChatResponseUpdate(ChatRole.Assistant, _preflight.FastPathReply)
            {
                ModelId = $"gi-system1:{_preflight.FastPathRoute}",
            };
            yield break;
        }

        UsedSystemOneFastPath = false;
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }
}
