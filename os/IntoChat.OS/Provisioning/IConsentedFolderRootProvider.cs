namespace IntoChat.Devices;

public interface IConsentedFolderRootProvider
{
    Task<string[]> GetConsentedRootsAsync(string brainId, CancellationToken cancellationToken = default);
}
