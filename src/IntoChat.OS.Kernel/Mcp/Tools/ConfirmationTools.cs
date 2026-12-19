using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)]
internal sealed class ConfirmationTools(INeuronProxies brain, McpCaller caller, ILogger<ConfirmationTools> logger)
    : KernelToolBase(caller, logger)
{
    internal const string ListName = "confirmations_list";
    internal const string DecideName = "confirmations_decide";

    [McpServerTool(Name = ListName), Description("List pending confirmations in the authenticated owner brain's confirmation inbox.")]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default)
        => ExecuteAsync<ConfirmationTools>(async () =>
        {
            var stamped = RequireOwnerPerson(ListName);
            var inbox = brain.Get<IConfirmationInbox>(IConfirmationRequests.Of(stamped.Brain));
            var snapshot = await inbox.Read().WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(snapshot, KernelMcpJsonContext.Default.ConfirmationInbox);
        });

    private Caller RequireOwnerPerson(string tool)
    {
        var stamped = Stamp(tool);
        if (stamped.Actor is not Actor.Person || !stamped.IsOwnerPresent || !stamped.IsPersonInPerson(stamped.Brain))
        {
            throw new UnauthorizedAccessException($"'{tool}' requires a direct owner person caller proved by the loopback edge.");
        }

        return stamped;
    }
}

internal sealed record ConfirmationDecisionResult(bool Delivered, string PlanId, bool? Approved, int? OptionIndex);
