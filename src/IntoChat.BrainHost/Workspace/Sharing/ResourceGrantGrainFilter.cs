using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Contracts;
using Orleans;

namespace IntoChat.Modules.Apps;

internal sealed class ResourceGrantGrainFilter(
    ICallerAmbient callers,
    IResourceGrantStore grants) : IIncomingGrainCallFilter
{
    public async Task Invoke(IIncomingGrainCallContext context)
    {
        if (context.Grain is INeuron target &&
            callers.Current is { } caller &&
            caller.Brain != target.Id.Brain &&
            !target.Id.Brain.IsSystem &&
            caller.Actor is not Actor.Kernel &&
            context.InterfaceMethod.IsDefined(typeof(ShareableAttribute), inherit: false))
        {
            var grantee = caller.For?.Account
                ?? throw new UnauthorizedAccessException($"Cross-brain call to '{target.Id}' requires an account.");

            var role = await grants.GetRoleAsync(target.Id, new AccountId(grantee)).ConfigureAwait(true);
            if (role is AccessRole.Viewer && !context.InterfaceMethod.IsDefined(typeof(Orleans.Concurrency.ReadOnlyAttribute), inherit: false))
            {
                throw new UnauthorizedAccessException($"Editor role required on '{target.Id}' for '{grantee}'.");
            }
        }

        await context.Invoke().ConfigureAwait(true);
    }
}
