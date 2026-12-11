using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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
internal sealed class ConfirmationTools(INeuronProxies brain, McpCaller caller, ILogger<ConfirmationTools>? logger = null)
{
    internal const string ListName = "confirmations_list";
    internal const string DecideName = "confirmations_decide";

    private static readonly JsonSerializerOptions Json = KernelMcpJsonContext.Default.Options;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ConfirmationTools>.Instance;

    [McpServerTool(Name = ListName), Description("List pending confirmations in the authenticated owner brain's confirmation inbox.")]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ConfirmationTools>(async () =>
        {
            var stamped = RequireOwnerPerson(ListName);
            var inbox = brain.Get<IConfirmationInbox>(IConfirmationRequests.Of(stamped.Brain));
            var snapshot = await inbox.Read().WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(snapshot, Json);
        }, _logger);

    [McpServerTool(Name = DecideName), Description("Approve, deny, or select an option on a pending confirmation plan as the authenticated owner person.")]
    public Task<CallToolResult> Decide(
        [Description("Confirmation plan id to decide.")] string planId,
        [Description("True to approve, false to deny (ignored when optionIndex is specified).")] bool? approve = null,
        [Description("Optional zero-based option index for multi-option confirmation prompts.")] int? optionIndex = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ConfirmationTools>(async () =>
        {
            if (!ConfirmationPlanId.IsWellFormed(planId) || (approve is null && optionIndex is null))
            {
                throw new ArgumentException($"A confirmation decision names its planId (1..{ConfirmationPlanId.MaxLength} chars) and approve or optionIndex.");
            }

            var stamped = RequireOwnerPerson(DecideName);
            var inbox = brain.Get<IConfirmationInbox>(IConfirmationRequests.Of(stamped.Brain));
            if (optionIndex is { } index)
            {
                await inbox.ResolveOption(planId, index).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await inbox.Resolve(planId, approve!.Value).WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            var decision = new ConfirmationDecisionResult(Delivered: true, PlanId: planId, Approved: optionIndex is null ? approve : null, OptionIndex: optionIndex);
            return McpToolResults.Json(decision, Json);
        }, _logger);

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
