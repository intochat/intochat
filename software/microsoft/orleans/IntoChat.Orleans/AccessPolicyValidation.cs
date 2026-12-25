using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Capabilities.Identity;

namespace IntoChat.Modules.Identity.Hosting;

public sealed class AccessPolicyValidation(
    IEnumerable<IIncomingGrainCallFilter> filters,
    IntoChat.Access.IAppGrantStore? grantStore = null,
    IPresenceProof? presenceProof = null,
    IBrainAccess? brainAccess = null) : IStartupTask
{
    public Task Execute(CancellationToken cancellationToken)
    {
        _ = presenceProof;
        _ = brainAccess;

        if (!filters.OfType<SiloAccessCallFilter>().Any())
        {
            throw new InvalidOperationException("Fail-closed security check: SiloAccessCallFilter is not registered as an IIncomingGrainCallFilter on the silo.");
        }

        if (grantStore is null)
        {
            throw new InvalidOperationException("Fail-closed security check: IAppGrantStore is not registered.");
        }

        return Task.CompletedTask;
    }
}
