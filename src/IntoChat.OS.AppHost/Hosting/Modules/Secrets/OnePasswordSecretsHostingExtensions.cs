using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.AppHost.Hosting.Modules.Secrets;

/// <summary>
/// Aspire AppHost extensions for running a self-hosted 1Password Connect Server (API + Sync containers)
/// and wiring <c>IntoChatOS:Secrets:OnePassword</c> into OS kernel resources.
/// </summary>
public static class OnePasswordSecretsHostingExtensions
{
    public const string ConnectApiImage = "1password/connect-api";
    public const string ConnectSyncImage = "1password/connect-sync";
    public const string DefaultImageTag = "latest";
    public const string HttpEndpointName = "http";

    /// <summary>
    /// Adds self-hosted 1Password Connect API and Sync containers sharing a volume and credentials file.
    /// </summary>
    public static IResourceBuilder<ContainerResource> AddOnePasswordConnect(
        this IDistributedApplicationBuilder builder,
        string name,
        string credentialsJsonHostPath,
        string imageTag = DefaultImageTag)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialsJsonHostPath);

        const string credentialsContainerPath = "/home/opuser/.op/1password-credentials.json";
        var dataVolumeName = $"{name}-data";

        var sync = builder.AddContainer($"{name}-sync", ConnectSyncImage, imageTag)
            .WithBindMount(credentialsJsonHostPath, credentialsContainerPath, isReadOnly: true)
            .WithVolume(dataVolumeName, "/home/opuser/.op/data");

        var api = builder.AddContainer(name, ConnectApiImage, imageTag)
            .WithHttpEndpoint(targetPort: 8080, name: HttpEndpointName)
            .WithBindMount(credentialsJsonHostPath, credentialsContainerPath, isReadOnly: true)
            .WithVolume(dataVolumeName, "/home/opuser/.op/data")
            .WaitFor(sync);

        return api;
    }

    /// <summary>
    /// Wires a 1Password Connect server endpoint and bearer token into a resource's configuration.
    /// </summary>
    public static IResourceBuilder<T> WithOnePasswordCredentialVault<T>(
        this IResourceBuilder<T> builder,
        IResourceBuilder<ContainerResource> connectApi,
        IResourceBuilder<ParameterResource> connectToken) where T : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectApi);
        ArgumentNullException.ThrowIfNull(connectToken);

        return builder
            .WithEnvironment("IntoChatOS__Secrets__OnePassword__Host", connectApi.GetEndpoint(HttpEndpointName))
            .WithEnvironment("IntoChatOS__Secrets__OnePassword__Token", connectToken);
    }
}
