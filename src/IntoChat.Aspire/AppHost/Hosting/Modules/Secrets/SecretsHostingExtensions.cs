using IntoChat.Aspire.Hosting;
using IntoChat.Software.Vaultwarden.Server;
using Microsoft.Extensions.Configuration;

namespace IntoChat.AppHost.Hosting.Modules.Secrets;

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

    public static IResourceBuilder<ContainerResource> AddVaultwarden(
        this IDistributedApplicationBuilder builder,
        string name = VaultwardenName,
        int? port = null,
        string imageTag = "latest")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var baseDescriptor = VaultwardenPackage.Descriptor;
        var descriptor = baseDescriptor with
        {
            OciImage = $"{VaultwardenImage}:{imageTag}",
            Hosting = (baseDescriptor.Hosting ?? new IntoChat.Software.SoftwareHosting()) with
            {
                ResourceName = name,
                Endpoints = [new(HttpEndpointName, TargetPort: 80, HostPort: port)],
                Volumes = [new($"{name}-data", "/data")],
                ExplicitStart = false,
            },
        };
        return builder.AddSoftwareContainer(descriptor, resourceName: name);
    }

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

    internal static IResourceBuilder<ParameterResource> VaultSecretParameter(IDistributedApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Resources.OfType<ParameterResource>()
            .FirstOrDefault(resource => string.Equals(resource.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing
            ? builder.CreateResourceBuilder(existing)
            : builder.AddParameter(name, secret: true);
    }
}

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
        ApplyVaultwarden(builder, configuration);
        ApplyOnePassword(builder, configuration);
    }

    private void ApplyVaultwarden<TResource>(IResourceBuilder<TResource> builder, IConfiguration configuration)
        where TResource : IResourceWithEnvironment
    {
        if (!configuration.GetValue<bool>(SecretsHostingExtensions.VaultwardenLocalContainerKey))
        {
            return;
        }

        var vaultwarden = brain.HasResource(SecretsHostingExtensions.VaultwardenName)
            ? ExistingContainer(SecretsHostingExtensions.VaultwardenName)
            : brain.ApplicationBuilder.AddVaultwarden();
        _ = builder
            .WithEnvironment("IntoChatOS__Secrets__Vaultwarden__Host", vaultwarden.GetEndpoint(SecretsHostingExtensions.HttpEndpointName))
            .WithEnvironment("IntoChatOS__Secrets__Vaultwarden__ApiToken",
                SecretsHostingExtensions.VaultSecretParameter(brain.ApplicationBuilder, SecretsHostingExtensions.VaultwardenTokenParameter));
    }

    private void ApplyOnePassword<TResource>(IResourceBuilder<TResource> builder, IConfiguration configuration)
        where TResource : IResourceWithEnvironment
    {
        if (!configuration.GetValue<bool>(SecretsHostingExtensions.OnePasswordLocalContainerKey))
        {
            return;
        }

        var credentialsFile = configuration[SecretsHostingExtensions.OnePasswordCredentialsFileKey];
        if (string.IsNullOrWhiteSpace(credentialsFile))
        {
            throw new InvalidOperationException(
                $"{SecretsHostingExtensions.OnePasswordLocalContainerKey} launches a 1Password Connect server, so {SecretsHostingExtensions.OnePasswordCredentialsFileKey} must name the host's 1password-credentials.json.");
        }

        var connect = brain.HasResource(SecretsHostingExtensions.OnePasswordName)
            ? ExistingContainer(SecretsHostingExtensions.OnePasswordName)
            : brain.ApplicationBuilder.AddOnePasswordConnect(credentialsFile.Trim());
        builder
            .WithEnvironment("IntoChatOS__Secrets__OnePassword__Host", connect.GetEndpoint(SecretsHostingExtensions.HttpEndpointName))
            .WithEnvironment("IntoChatOS__Secrets__OnePassword__Token",
                SecretsHostingExtensions.VaultSecretParameter(brain.ApplicationBuilder, SecretsHostingExtensions.OnePasswordTokenParameter));
    }

    private IResourceBuilder<ContainerResource> ExistingContainer(string name)
        => brain.ApplicationBuilder.CreateResourceBuilder(
            brain.ApplicationBuilder.Resources.OfType<ContainerResource>()
                .First(resource => string.Equals(resource.Name, name, StringComparison.OrdinalIgnoreCase)));
}
