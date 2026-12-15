using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

/// <summary>
/// <see cref="AIContextProvider"/> managing an agent turn's tiered tool surface (Tier 0 language-agnostic core tools,
/// Tier 1 contextual/MCP/open-app tools, and Tier 2 dynamic widening via <c>tools_search</c>, <c>neurons_search</c>,
/// app launch, and <c>artcraft_activate_studio</c>).
/// </summary>
internal sealed class TieredToolContextProvider(
    List<AITool> activeTools,
    string? runtimeInstructions = null,
    IReadOnlyList<ChatMessage>? contextMessages = null) : AIContextProvider
{
    public IReadOnlyList<AITool> ActiveTools => activeTools;

    protected override ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
        => new(new AIContext
        {
            Instructions = runtimeInstructions,
            Messages = contextMessages,
            Tools = activeTools.Count > 0 ? [.. activeTools] : null,
        });
}
