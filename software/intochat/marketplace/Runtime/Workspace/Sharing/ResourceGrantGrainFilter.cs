using System.Globalization;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans.Concurrency;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Sharing;

internal sealed class ResourceGrantGrainFilter(
    ICallerAmbient callers,
    IResourceGrantStore grants) : IIncomingGrainCallFilter
{
    public async Task Invoke(IIncomingGrainCallContext context)
    {
        if (TryResolveTargetId(context, out var targetId) &&
            callers.Current is { } caller &&
            caller.Brain != targetId.Brain &&
            !targetId.Brain.IsSystem &&
            caller.Actor is not Actor.Kernel &&
            context.InterfaceMethod.IsDefined(typeof(ShareableAttribute), inherit: false))
        {
            var grantee = caller.For?.Account
                ?? throw new UnauthorizedAccessException($"Cross-brain call to '{targetId}' requires an account.");

            var role = await grants.GetRoleAsync(targetId, new AccountId(grantee)).ConfigureAwait(true);
            if (role is AccessRole.Viewer && !context.InterfaceMethod.IsDefined(typeof(ReadOnlyAttribute), inherit: false))
            {
                throw new UnauthorizedAccessException($"Editor role required on '{targetId}' for '{grantee}'.");
            }
        }

        await context.Invoke().ConfigureAwait(true);
    }

    private static bool TryResolveTargetId(IIncomingGrainCallContext context, out NeuronId targetId)
    {
        if (context.Grain is Neuron neuron)
        {
            targetId = neuron.Id;
            return true;
        }

        if (context.Grain is Neuron)
        {
            var rawKey = context.TargetId.Key.ToString();
            if (!string.IsNullOrWhiteSpace(rawKey) && NeuronId.TryParse(rawKey, CultureInfo.InvariantCulture, out targetId))
            {
                return true;
            }
        }

        targetId = default;
        return false;
    }
}
