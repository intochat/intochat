namespace IntoChat.OS.Host.Http;

public interface IBrainRouteInitializer
{
    ValueTask InitializeAsync(string accountId, string brainId, CancellationToken cancellationToken = default);
}
