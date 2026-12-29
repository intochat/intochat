using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IntoChat.Host.Configuration;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Memory;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal;

/// <summary>
/// True streaming MEAI <see cref="IChatClient"/> backed directly by <see cref="TurnPipeline"/>
/// for DevUI, AG-UI, and OpenAI Responses endpoints.
/// </summary>
internal sealed class StreamingAssistantChatClient(
    TurnPipeline pipeline,
    INeuronProxies proxies,
    ICallerAmbient? callerAmbient = null) : IChatClient
{
    public const string ServiceKey = "intochat.assistant";

    public ChatClientMetadata Metadata { get; } = new("IntoChat.Assistant");

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            updates.Add(update);
        }

        return updates.ToChatResponse();
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var list = messages as IList<ChatMessage> ?? [.. messages];
        var rawPrompt = list.LastOrDefault(static m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        var instructions = options?.Instructions;
        if (string.IsNullOrWhiteSpace(instructions))
        {
            instructions = list.FirstOrDefault(static m => m.Role == ChatRole.System)?.Text;
        }

        var prompt = !string.IsNullOrWhiteSpace(instructions) && !string.IsNullOrWhiteSpace(rawPrompt)
            ? $"[Voice/Mode Directive: {instructions.Trim()}]\n{rawPrompt}"
            : rawPrompt;

        var history = list
            .Where(static m => m.Role != ChatRole.System && !string.IsNullOrWhiteSpace(m.Text))
            .Select(static m => new ChatTurnMessage(
                m.Role == ChatRole.Assistant ? "assistant" : "user",
                m.AuthorName ?? (m.Role == ChatRole.Assistant ? "Assistant" : "owner"),
                m.Text))
            .ToArray();

        var caller = callerAmbient?.Current;
        var brain = caller?.Brain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
        var convId = options?.ConversationId is { Length: > 0 } cid ? cid : "devui";
        var explicitModel = !string.IsNullOrWhiteSpace(options?.ModelId) ? new ModelId(options.ModelId) : (ModelId?)null;

        var req = new AgentTurnRequested(
            ConversationId: convId,
            UserEntryId: $"devui-{Guid.NewGuid():N}",
            AgentHandle: ChatDefaults.DefaultAgentId,
            Prompt: prompt,
            Authority: AgentTurnAuthority.OwnerTrusted(),
            ReplySink: null,
            ExplicitModel: explicitModel);

        var channel = Channel.CreateBounded<ChatResponseUpdate>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true,
        });

        var runTask = Task.Run(async () =>
        {
            try
            {
                var result = await pipeline.ExecuteTurnAsync(
                    brain,
                    () => proxies.Get<IDecisionGate>(new NeuronId(brain, IDecisionGate.TypeName, IDecisionGate.DefaultKey)),
                    () => proxies.Get<IMemory>(new NeuronId(brain, IMemory.TypeName, IMemory.DefaultKey)),
                    req,
                    history,
                    sink: null,
                    getModels: () => proxies.Get<IModelRegistry>(new NeuronId(brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey)),
                    onResponseUpdate: async (update, ct) => await channel.Writer.WriteAsync(update, ct),
                    ct: cancellationToken);

                if (!string.IsNullOrWhiteSpace(result.Error))
                {
                    await channel.Writer.WriteAsync(
                        new ChatResponseUpdate(ChatRole.Assistant, $"Error: {result.Error}") { ModelId = result.ModelId },
                        cancellationToken);
                }

                channel.Writer.TryComplete();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                channel.Writer.TryComplete(ex);
            }
        }, CancellationToken.None);

        await foreach (var update in channel.Reader.ReadAllAsync(cancellationToken))
        {
            yield return update;
        }

        await runTask;
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}
