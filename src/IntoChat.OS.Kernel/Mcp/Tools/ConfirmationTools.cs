using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

/// <summary>
/// Owner-person confirmation tools exposed only when the edge proved a person at this machine:
/// the local-dev loopback proof on <c>/mcp</c> (<c>IntoChatOS:Edge:TrustLoopbackAgents</c>).
/// Never exposed on <c>/mcp</c> or <c>/brains/{brainId}/mcp</c>.
/// </summary>
[McpServerToolType]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)]
internal sealed class ConfirmationTools(INeuronProxies brain, McpCaller caller, ILogger<ConfirmationTools> logger)
{
    internal const string ListName = "confirmations_list";
    internal const string DecideName = "confirmations_decide";

    private readonly ILogger _logger = logger;

    [McpServerTool(Name = ListName), Description("List pending confirmations in the authenticated owner brain's confirmation inbox.")]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ConfirmationTools>(async () =>
        {
            var stamped = RequireOwnerPerson(ListName);
            var inbox = brain.Get<IConfirmationInbox>(IConfirmationRequests.Of(stamped.Brain));
            var snapshot = await inbox.Read().WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(snapshot, KernelMcpJsonContext.Default.ConfirmationInbox);
        }, _logger);

    // [PersonOnly] confirmation decisions are never exposed as an MCP tool so autonomous agents cannot self-approve.
    // A person answers confirmations directly through the authenticated shell /confirmations/{planId} endpoint.

    private Caller RequireOwnerPerson(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (stamped.Actor is not Actor.Person || !stamped.IsOwnerPresent || !stamped.IsPersonInPerson(stamped.Brain))
        {
            throw new UnauthorizedAccessException($"'{tool}' requires a direct owner person caller proved by the loopback edge.");
        }

        return stamped;
    }
}

internal sealed record ConfirmationDecisionResult(bool Delivered, string PlanId, bool? Approved, int? OptionIndex);
