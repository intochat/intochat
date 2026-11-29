using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Tests.Support.Fakes.AI;

/// <summary>
/// An <see cref="IChatClient"/> that answers every call with one fixed reply and records what each call was given:
/// the messages and the options (instructions and offered tools).
/// </summary>
public sealed class RecordingChatClient(string reply) : IChatClient
{
    private readonly ConcurrentQueue<RecordedChatCall> _calls = new();

    public IReadOnlyList<RecordedChatCall> Calls => [.. _calls];

    public int CallCount => _calls.Count;

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _calls.Enqueue(new RecordedChatCall([.. messages], options?.Instructions, [.. (options?.Tools ?? []).Select(static tool => tool.Name)]));
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)) { ModelId = "recording" });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates()) { yield return update; }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
        // Registered as a singleton across turns.
    }
}

/// <summary>One call a <see cref="RecordingChatClient"/> answered.</summary>
public sealed record RecordedChatCall(ChatMessage[] Messages, string? Instructions, string[] Tools);
