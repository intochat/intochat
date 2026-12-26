using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Identity.Hosting;

internal sealed class AccessPolicyValidation(
    IEnumerable<IIncomingGrainCallFilter> filters,
    IntoChat.Sdk.Identity.Access.IAppGrantStore? grantStore = null,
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