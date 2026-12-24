using System.Globalization;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.UI;
using Orleans.Concurrency;

namespace IntoChat.Modules.Apps;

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

        if (context.Grain is AggregateGrainBase)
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
