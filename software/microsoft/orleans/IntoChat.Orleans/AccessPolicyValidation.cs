using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Capabilities.Identity;

namespace IntoChat.Modules.Identity.Hosting;

public sealed class AccessPolicyValidation(IServiceProvider services) : IStartupTask
{
    public Task Execute(CancellationToken cancellationToken)
    {
        _ = services.GetService<IPresenceProof>();
        _ = services.GetService<IBrainAccess>();

        if (!services.GetServices<IIncomingGrainCallFilter>().OfType<SiloAccessCallFilter>().Any())
        {
            throw new InvalidOperationException("Fail-closed security check: SiloAccessCallFilter is not registered as an IIncomingGrainCallFilter on the silo.");
        }

        if (services.GetService<IntoChat.Access.IAppGrantStore>() is null)
        {
            throw new InvalidOperationException("Fail-closed security check: IAppGrantStore is not registered.");
        }

        return Task.CompletedTask;
    }
}
