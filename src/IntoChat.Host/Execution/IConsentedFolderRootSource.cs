namespace IntoChat.Host.Execution;

public interface IConsentedFolderRootSource
{
    Task<string[]> GetConsentedRootsAsync(string brainId, CancellationToken cancellationToken = default);
}
