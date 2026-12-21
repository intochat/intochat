using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Devices;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

internal sealed class ConsentedFolderRootSourceAdapter(
    IConsentedFolderRootProvider? rootProvider = null) : IConsentedFolderRootSource
{
    public Task<string[]> GetConsentedRootsAsync(string brainId, CancellationToken cancellationToken = default)
        => rootProvider is null
            ? Task.FromResult<string[]>([])
            : rootProvider.GetConsentedRootsAsync(brainId, cancellationToken);
}
