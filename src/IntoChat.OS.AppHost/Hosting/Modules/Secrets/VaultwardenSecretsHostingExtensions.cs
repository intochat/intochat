using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.AppHost.Hosting.Modules.Secrets;

/// <summary>
/// Aspire AppHost extensions for running a 100% self-hosted Vaultwarden (Bitwarden-compatible) container
/// with its built-in Web Vault UI and wiring <c>IntoChatOS:Secrets:Vaultwarden</c> into OS kernel resources.
/// </summary>
public static class VaultwardenSecretsHostingExtensions
{
    public const string DefaultImage = "vaultwarden/server";
    public const string DefaultImageTag = "latest";
    public const string HttpEndpointName = "http";

    /// <summary>
    /// Adds a self-hosted Vaultwarden container with persistent data volume and built-in Web Vault UI.
    /// </summary>
    public static IResourceBuilder<ContainerResource> AddVaultwarden(
        this IDistributedApplicationBuilder builder,
        string name = "vaultwarden",
        int? port = null,
        string imageTag = DefaultImageTag)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return builder.AddContainer(name, DefaultImage, imageTag)
            .WithHttpEndpoint(port: port, targetPort: 80, name: HttpEndpointName)
            .WithVolume($"{name}-data", "/data")
            .WithEnvironment("SIGNUPS_ALLOWED", "true");
    }

    /// <summary>
    /// Wires a Vaultwarden server endpoint and API token into a resource's configuration.
    /// </summary>
    public static IResourceBuilder<T> WithVaultwardenCredentialVault<T>(
        this IResourceBuilder<T> builder,
        IResourceBuilder<ContainerResource> vaultwarden,
        IResourceBuilder<ParameterResource> apiToken) where T : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(vaultwarden);
        ArgumentNullException.ThrowIfNull(apiToken);

        return builder
            .WithEnvironment("IntoChatOS__Secrets__Vaultwarden__Host", vaultwarden.GetEndpoint(HttpEndpointName))
            .WithEnvironment("IntoChatOS__Secrets__Vaultwarden__ApiToken", apiToken);
    }
}
