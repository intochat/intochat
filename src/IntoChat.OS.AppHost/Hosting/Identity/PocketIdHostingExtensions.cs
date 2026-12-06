using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.AppHost.Hosting.Identity;

/// <summary>
/// Aspire AppHost extensions for running a self-hosted Passkey-first OIDC Identity Provider (Pocket ID)
/// and wiring standard OIDC authentication configuration into IntoChat OS kernel resources.
/// </summary>
public static class PocketIdHostingExtensions
{
    public const string DefaultImage = "ghcr.io/pocket-id/pocket-id";
    public const string DefaultImageTag = "latest";
    public const string HttpEndpointName = "http";

    /// <summary>
    /// Adds a self-hosted Pocket ID container with persistent data volume for Passkey-based OIDC sign-in.
    /// </summary>
    public static IResourceBuilder<ContainerResource> AddPocketId(
        this IDistributedApplicationBuilder builder,
        string name = "pocket-id",
        int? port = null,
        string imageTag = DefaultImageTag)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return builder.AddContainer(name, DefaultImage, imageTag)
            .WithHttpEndpoint(port: port, targetPort: 1411, name: HttpEndpointName)
            .WithVolume($"{name}-data", "/app/backend/data")
            .WithEnvironment("TRUST_PROXY", "true");
    }

    /// <summary>
    /// Wires Pocket ID OIDC authority and client credentials into a kernel/gateway resource.
    /// </summary>
    public static IResourceBuilder<T> WithPocketIdOidc<T>(
        this IResourceBuilder<T> builder,
        IResourceBuilder<ContainerResource> pocketId,
        string clientId,
        IResourceBuilder<ParameterResource> clientSecret) where T : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(pocketId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(clientSecret);

        return builder
            .WithEnvironment("IntoChatOS__Auth__Oidc__Authority", pocketId.GetEndpoint(HttpEndpointName))
            .WithEnvironment("IntoChatOS__Auth__Oidc__ClientId", clientId)
            .WithEnvironment("IntoChatOS__Auth__Oidc__ClientSecret", clientSecret);
    }
}
