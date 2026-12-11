using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.AppHost.Hosting.Modules.Secrets;

/// <summary>
/// Self-hosted credential-vault backings for a local run: Vaultwarden (Bitwarden-compatible) and a 1Password Connect
/// server. The launched container carries the configuration the kernel reads through
/// <c>IntoChatOS:Secrets:Vaultwarden</c> / <c>IntoChatOS:Secrets:OnePassword</c>, so it backs <c>SecretsBackendHosting</c>
/// instead of sitting beside it as a second integration.
/// </summary>
public static class SecretsHostingExtensions
{
    public const string VaultwardenName = "vaultwarden";
    public const string OnePasswordName = "onepassword-connect";
    public const string HttpEndpointName = "http";

    public const string VaultwardenTokenParameter = "vaultwarden-api-token";
    public const string OnePasswordTokenParameter = "onepassword-connect-token";

    internal const string VaultwardenLocalContainerKey = "IntoChatOS:Secrets:Vaultwarden:LocalContainer";
    internal const string OnePasswordLocalContainerKey = "IntoChatOS:Secrets:OnePassword:LocalContainer";
    internal const string OnePasswordCredentialsFileKey = "IntoChatOS:Secrets:OnePassword:CredentialsFile";

    private const string ConnectCredentialsContainerPath = "/home/opuser/.op/1password-credentials.json";
    private const string VaultwardenImage = "vaultwarden/server";
    private const string ConnectApiImage = "1password/connect-api";
    private const string ConnectSyncImage = "1password/connect-sync";

    /// <summary>Adds a Vaultwarden container with its own data volume and Web Vault UI.</summary>
    public static IResourceBuilder<ContainerResource> AddVaultwarden(
        this IDistributedApplicationBuilder builder,
        string name = VaultwardenName,
        int? port = null,
        string imageTag = "latest")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return builder.AddContainer(name, VaultwardenImage, imageTag)
            .WithHttpEndpoint(port: port, targetPort: 80, name: HttpEndpointName)
            .WithVolume($"{name}-data", "/data")
            .WithEnvironment("SIGNUPS_ALLOWED", "true");
    }

    /// <summary>Adds the 1Password Connect API and Sync containers sharing one credentials file and data volume.</summary>
    public static IResourceBuilder<ContainerResource> AddOnePasswordConnect(
        this IDistributedApplicationBuilder builder,
        string credentialsJsonHostPath,
        string name = OnePasswordName,
        string imageTag = "latest")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialsJsonHostPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var dataVolumeName = $"{name}-data";

        var sync = builder.AddContainer($"{name}-sync", ConnectSyncImage, imageTag)
            .WithBindMount(credentialsJsonHostPath, ConnectCredentialsContainerPath, isReadOnly: true)
            .WithVolume(dataVolumeName, "/home/opuser/.op/data");

        return builder.AddContainer(name, ConnectApiImage, imageTag)
            .WithHttpEndpoint(targetPort: 8080, name: HttpEndpointName)
            .WithBindMount(credentialsJsonHostPath, ConnectCredentialsContainerPath, isReadOnly: true)
            .WithVolume(dataVolumeName, "/home/opuser/.op/data")
            .WaitFor(sync);
    }

    // A token parameter is a secret read from user secrets or the deployment's parameters; reuse it when another
    // backing already declared the name instead of registering it twice.
    internal static IResourceBuilder<ParameterResource> VaultSecretParameter(IDistributedApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Resources.OfType<ParameterResource>()
            .FirstOrDefault(resource => string.Equals(resource.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing
            ? builder.CreateResourceBuilder(existing)
            : builder.AddParameter(name, secret: true);
    }
}

/// <summary>
/// Launches a credential-vault container for a local run, on request, and hands the OS the keys its secrets backend
/// binds. Off unless <c>IntoChatOS:Secrets:{Vaultwarden,OnePassword}:LocalContainer</c> is true, and never in publish
/// mode: a deployment brings its own 1Password Connect or Vaultwarden and configures the kernel directly.
/// </summary>
internal sealed class SecretsVaultProjection(IntoChatOSBuilder brain) : IntoChatOSModuleProjection
{
    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (brain.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            return;
        }

        var configuration = brain.ApplicationBuilder.Configuration;
        if (configuration.GetValue<bool>(SecretsHostingExtensions.VaultwardenLocalContainerKey))
        {
            var vaultwarden = brain.HasResource(SecretsHostingExtensions.VaultwardenName)
                ? ExistingVaultwarden()
                : brain.ApplicationBuilder.AddVaultwarden();
            builder
                .WithEnvironment("IntoChatOS__Secrets__Vaultwarden__Host", vaultwarden.GetEndpoint(SecretsHostingExtensions.HttpEndpointName))
                .WithEnvironment("IntoChatOS__Secrets__Vaultwarden__ApiToken",
                    SecretsHostingExtensions.VaultSecretParameter(brain.ApplicationBuilder, SecretsHostingExtensions.VaultwardenTokenParameter));
        }

        if (!configuration.GetValue<bool>(SecretsHostingExtensions.OnePasswordLocalContainerKey))
        {
            return;
        }

        var credentialsFile = configuration[SecretsHostingExtensions.OnePasswordCredentialsFileKey];
        if (string.IsNullOrWhiteSpace(credentialsFile))
        {
            throw new InvalidOperationException(
                $"{SecretsHostingExtensions.OnePasswordLocalContainerKey} launches a 1Password Connect server, so "
                + $"{SecretsHostingExtensions.OnePasswordCredentialsFileKey} must name the host's 1password-credentials.json.");
        }

        var connect = brain.HasResource(SecretsHostingExtensions.OnePasswordName)
            ? ExistingOnePasswordConnect()
            : brain.ApplicationBuilder.AddOnePasswordConnect(credentialsFile.Trim());
        builder
            .WithEnvironment("IntoChatOS__Secrets__OnePassword__Host", connect.GetEndpoint(SecretsHostingExtensions.HttpEndpointName))
            .WithEnvironment("IntoChatOS__Secrets__OnePassword__Token",
                SecretsHostingExtensions.VaultSecretParameter(brain.ApplicationBuilder, SecretsHostingExtensions.OnePasswordTokenParameter));
    }

    private IResourceBuilder<ContainerResource> ExistingVaultwarden() =>
        brain.ApplicationBuilder.CreateResourceBuilder(
            brain.ApplicationBuilder.Resources.OfType<ContainerResource>()
                .First(resource => string.Equals(resource.Name, SecretsHostingExtensions.VaultwardenName, StringComparison.OrdinalIgnoreCase)));

    private IResourceBuilder<ContainerResource> ExistingOnePasswordConnect() =>
        brain.ApplicationBuilder.CreateResourceBuilder(
            brain.ApplicationBuilder.Resources.OfType<ContainerResource>()
                .First(resource => string.Equals(resource.Name, SecretsHostingExtensions.OnePasswordName, StringComparison.OrdinalIgnoreCase)));
}
