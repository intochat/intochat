using Orleans.Runtime;

namespace IntoChat.OS.Modules.Identity.Directory;

// The deployment's storage identity; the bootstrap owner is provisioned by MachineRegistration (R59).
internal sealed class IdentityStartup(DeploymentStorageIdentity storageIdentity) : IStartupTask
{
    public Task Execute(CancellationToken cancellationToken)
        => storageIdentity.BindAsync(cancellationToken);
}
