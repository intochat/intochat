using DigitalBrain.Access;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

/// <summary>
/// <see cref="DelegatingAIFunction"/> decorator that stamps <see cref="EdgeAuthority"/> and agent identity
/// around any <see cref="AIFunction"/> invocation and normalizes domain rule errors into tool error payloads.
/// </summary>
internal sealed class EdgeScopedAIFunction(AIFunction innerFunction, EdgeAuthority? edge, string conversation)
    : DelegatingAIFunction(innerFunction)
{
    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
        => await AgentTools.Marked(
            edge,
            conversation,
            async () => await base.InvokeCoreAsync(arguments, cancellationToken).ConfigureAwait(false) ?? new { ok = true })
            .ConfigureAwait(false);
}
