using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.WebBrowser;
using IntoChat.OS.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Modules.Flutter;

internal static class ConfirmationEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        BrainRouteGroups.Brain(endpoints, "/confirmations").AddEndpointFilter(ModuleRouteGuard.Guard)
            .MapPost("/{**planId}", (HttpContext http, string planId, ConfirmationAnswer input, INeuronProxies brain, CancellationToken ct)
                => Answer(planId, input, brain, BrainScope.CurrentId(), HttpCaller.Current(http), ct));
    }

    internal static async Task<IResult> Answer(string planId, ConfirmationAnswer input, INeuronProxies brain, string scope, Caller? caller, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(brain);
        if (!ConfirmationPlanId.IsWellFormed(planId) || (input.Approve is null && input.OptionIndex is null))
        {
            throw new ArgumentException("A confirmation answer names its plan and approve or optionIndex.");
        }
        ShellPresenceGate.RequireDirectPerson(caller, scope);
        var inbox = brain.Get<IConfirmationInbox>(IConfirmationInbox.Key(scope));
        if (input.OptionIndex is { } optionIndex) { await inbox.ResolveOption(planId, optionIndex).WaitAsync(ct); }
        else { await inbox.Resolve(planId, input.Approve!.Value).WaitAsync(ct); }
        return TypedResults.Json(new DeliveredResponse(), WorkspaceJsonContext.Default.DeliveredResponse);
    }

    internal sealed record ConfirmationAnswer(bool? Approve, int? OptionIndex = null);
}
