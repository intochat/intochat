using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

/// <summary>
/// Owner-person confirmation tools exposed ONLY on the loopback dev-only <c>/mcp/owner-person</c> seam.
/// Never exposed on <c>/mcp</c> or <c>/brains/{brainId}/mcp</c>.
/// </summary>
[McpServerToolType]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)]
internal sealed class ConfirmationTools(INeuronProxies brain, McpCaller caller)
{
    private const int MaxPlanId = 128;
    internal const string ListName = "confirmations_list";
    internal const string DecideName = "confirmations_decide";

    private static readonly JsonSerializerOptions Json = KernelMcpJsonContext.Default.Options;

    [McpServerTool(Name = ListName), Description("List pending confirmations in the authenticated owner brain's confirmation inbox.")]
    public async Task<CallToolResult> List(CancellationToken cancellationToken = default)
    {
        try
        {
            var stamped = RequireOwnerPerson(ListName);
            var inbox = brain.Get<IConfirmationInbox>(IConfirmationRequests.Of(stamped.Brain));
            var snapshot = await inbox.Read().WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Text(JsonSerializer.Serialize(snapshot, Json));
        }
        catch (Exception error) when (McpToolResults.Mapped(error))
        {
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmationTools>.Instance.LogSwallowed(error, "MCP confirmation list tool invocation failed.");
            return McpToolResults.Failure(error);
        }
    }

    [McpServerTool(Name = DecideName), Description("Approve, deny, or select an option on a pending confirmation plan as the authenticated owner person.")]
    public async Task<CallToolResult> Decide(
        [Description("Confirmation plan id to decide.")] string planId,
        [Description("True to approve, false to deny (ignored when optionIndex is specified).")] bool? approve = null,
        [Description("Optional zero-based option index for multi-option confirmation prompts.")] int? optionIndex = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (planId is not { Length: > 0 and <= MaxPlanId } || string.IsNullOrWhiteSpace(planId) || (approve is null && optionIndex is null))
            {
                throw new ArgumentException("A confirmation decision names its planId (1..128 chars) and approve or optionIndex.");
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
            return McpToolResults.Text(JsonSerializer.Serialize(decision, Json));
        }
        catch (Exception error) when (McpToolResults.Mapped(error))
        {
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmationTools>.Instance.LogSwallowed(error, "MCP confirmation decide tool invocation failed.");
            return McpToolResults.Failure(error);
        }
    }

    private Caller RequireOwnerPerson(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (stamped.Actor is not Actor.Person || !stamped.IsOwnerPresent || !stamped.IsPersonInPerson(stamped.Brain))
        {
            throw new UnauthorizedAccessException($"'{tool}' requires a direct owner person caller on /mcp/owner-person.");
        }

        return stamped;
    }
}

internal sealed record ConfirmationDecisionResult(bool Delivered, string PlanId, bool? Approved, int? OptionIndex);
