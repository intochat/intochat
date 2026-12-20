using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.Cli;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class AntigravityChatClient(
    IAntigravityAgent agent,
    string modelId,
    string? effort = null) : IChatClient
{
    private readonly IAntigravityAgent _agent = agent ?? throw new ArgumentNullException(nameof(agent));
    private readonly ChatClientMetadata _metadata = new("Antigravity", new Uri("cli://antigravity"), modelId);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var prompt = ExtractLastUserPrompt(messages);
        var model = string.IsNullOrWhiteSpace(options?.ModelId) ? modelId : options.ModelId;
        var reply = await _agent.Ask(new AgentTurn(prompt, Model: model, Effort: effort), cancellationToken).ConfigureAwait(false);
        if (!reply.Succeeded)
        {
            var detail = string.IsNullOrWhiteSpace(reply.StandardError) ? reply.Text : reply.StandardError.Trim();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail) ? "Antigravity CLI exited with an error." : detail);
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply.Text))
        {
            ModelId = model,
            FinishReason = ChatFinishReason.Stop,
            Usage = reply.Usage is { } u ? new UsageDetails { InputTokenCount = u.InputTokens, OutputTokenCount = u.OutputTokens, TotalTokenCount = u.TotalTokens } : null,
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType == typeof(ChatClientMetadata) ? _metadata : null;

    public void Dispose() { }

    private static string ExtractLastUserPrompt(IEnumerable<ChatMessage> messages)
    {
        var lastUser = messages.LastOrDefault(static m => m.Role == ChatRole.User);
        var text = lastUser?.Text;
        return string.IsNullOrWhiteSpace(text) ? string.Join("\n", messages.Select(static m => m.Text).Where(static t => !string.IsNullOrWhiteSpace(t))) : text;
    }
}
