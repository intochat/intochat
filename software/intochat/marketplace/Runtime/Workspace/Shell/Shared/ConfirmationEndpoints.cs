using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.UI.Host.Protocol.WebBrowser;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;

internal sealed record DeliveredResponse(bool Delivered = true);

internal static class ConfirmationEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        BrainRouteGroups.Brain(endpoints, "/confirmations").AddEndpointFilter(ModuleRouteGuard.Guard)
            .MapPost("/{**planId}", (HttpContext http, string planId, ConfirmationAnswer input, INeuronProxies brain, CancellationToken ct)
                => Answer(planId, input, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), HttpCaller.Current(http), ct));
    }

    internal static async Task<IResult> Answer(string planId, ConfirmationAnswer input, INeuronProxies brain, string scope, Caller? caller, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(brain);
        if (!ConfirmationRequest.IsValidId(planId) || (input.Approve is null && input.OptionIndex is null))
        {
            throw new ArgumentException("A confirmation answer names its plan and approve or optionIndex.");
        }
        ShellPresenceGate.RequireDirectPerson(caller, scope);
        var gate = brain.Get<IConfirmations>(IConfirmations.Key(scope));
        await gate.Answer(planId, input.Approve ?? true, input.OptionIndex).WaitAsync(ct);
        return TypedResults.Json(new DeliveredResponse(), WorkspaceJsonContext.Default.DeliveredResponse);
    }

    internal sealed record ConfirmationAnswer(bool? Approve, int? OptionIndex = null);
}
