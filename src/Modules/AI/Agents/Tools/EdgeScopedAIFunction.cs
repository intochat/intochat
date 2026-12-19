using DigitalBrain.Access;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal sealed class EdgeScopedAIFunction(AIFunction innerFunction, EdgeAuthority? edge, string conversation)
    : DelegatingAIFunction(innerFunction)
{
    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        => await AgentTools.Marked(
            edge,
            conversation,
            async () => await base.InvokeCoreAsync(arguments, cancellationToken).ConfigureAwait(false) ?? new { ok = true })
            .ConfigureAwait(false);
}
