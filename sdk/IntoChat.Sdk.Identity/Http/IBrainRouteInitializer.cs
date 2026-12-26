namespace IntoChat.Sdk.Identity.Http;

public interface IBrainRouteInitializer
{
    ValueTask InitializeAsync(string accountId, string brainId, CancellationToken cancellationToken = default);
}
