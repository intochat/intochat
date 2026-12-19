using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

internal static class KernelEndpointHosting
{
    private static readonly string[] ForwardedKernelKeys =
    [
        IntoChatOSNames.CustodyConfigurationKey,
        "IntoChatOS:AspireDashboardUrl",
        "ASPIRE_DASHBOARD_URL",
        "DOTNET_DASHBOARD_URLS",
        "ASPIRE_DASHBOARD_MCP_ENDPOINT_URL",
        "ASPIRE_DASHBOARD_MCP_API_KEY",
        "DEVCONTAINER_ORCHESTRATOR_SOCKET",
        "IntoChatOS:DevContainers:SocketPath",
        "IntoChatOS:DevContainers:OrchestratorContainer",
        "IntoChatOS:DevContainers:ProxyPort",
    ];

    internal static void ConfigureLocalKernelEndpoints<TResource>(
        IResourceBuilder<TResource> kernel,
        IntoChatOSBuilder brain,
        IDistributedApplicationBuilder builder,
        DeploymentProfile profile)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        var envName = kernel.Resource is ProjectResource or DotnetProjectResource or ExecutableResource ? null : "ASPNETCORE_HTTPS_PORTS";
        kernel.WithHttpsEndpoint(name: "https", env: envName, isProxied: true);
        if (kernel.Resource is ExecutableResource executable)
        {
            builder.CreateResourceBuilder(executable).WithHttpsDeveloperCertificate();
        }

        kernel.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/devui/", DisplayText = "DevUI" });
        kernel.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/orleans/", DisplayText = "Orleans Dashboard" });
        kernel.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/relate/", DisplayText = "RelateDB Studio" });
        kernel.WithSignedInPageCommands(brain);
        if (!profile.Cloud)
        {
            ProjectLocalCheckout(kernel, builder);
        }
    }

    internal static void ApplyKernelEnvironment<TResource>(
        IResourceBuilder<TResource> kernel,
        IntoChatOSBuilder brain,
        IDistributedApplicationBuilder builder,
        DeploymentProfile profile,
        IntoChatKernelOptions? options,
        bool isContainer,
        IResourceBuilder<AzureBlobStorageContainerResource>? cookieProtection)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints, IResourceWithWaitSupport
    {
        var home = options?.HomeOverride ?? (isContainer ? "/data/home" : KernelExecutableHosting.KernelHome(brain, profile));
        kernel.WithReference(brain)
            .WithOsEnvironment(IntoChatOSNames.TopologyKey, profile.Topology)
            .WithOsEnvironment(IntoChatOSNames.HomeKey, home)
            .WithOsEnvironment(ModuleConfiguration.ConnectionsPublicOriginKey, $"http://localhost:{profile.UiPort}")
            .WithModuleOverrides(builder, profile);

        if (!kernel.Resource.Annotations.OfType<HealthCheckAnnotation>().Any())
        {
            kernel.WithHttpHealthCheck("/health", endpointName: "http");
        }

        if (cookieProtection is not null)
        {
            kernel.WaitFor(cookieProtection);
        }

        ForwardConfiguredKeys(kernel, builder, isContainer);
    }

    internal static void ProjectLocalCheckout<T>(IResourceBuilder<T> silo, IDistributedApplicationBuilder builder)
        where T : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(builder);
        var osRepoSection = builder.Configuration.GetSection("IntoChatOS:Repositories:os");
        var alreadyConfigured = !string.IsNullOrWhiteSpace(osRepoSection.Value) || osRepoSection.GetChildren().Any();
        if (!alreadyConfigured && FindCheckoutRoot(builder.AppHostDirectory) is { Length: > 0 } checkoutRoot)
        {
            silo.WithEnvironment("IntoChatOS__Repositories__os", checkoutRoot);
        }
    }

    internal static string? FindCheckoutRoot(string? startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory))
        {
            return null;
        }

        for (var dir = new DirectoryInfo(Path.GetFullPath(startDirectory)); dir is not null; dir = dir.Parent)
        {
            var gitMarker = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(gitMarker) || File.Exists(gitMarker))
            {
                return dir.FullName;
            }
        }

        return null;
    }

    internal static IResourceBuilder<AzureBlobStorageContainerResource> EnsureCookieProtectionContainer(
        IDistributedApplicationBuilder builder,
        IntoChatOSBuilder brain)
    {
        var containerName = brain.Identity!.ProtectionContainerName;
        var resourceName = brain.ResourceName(containerName);
        return builder.Resources.OfType<AzureBlobStorageContainerResource>()
            .FirstOrDefault(r => string.Equals(r.Name, resourceName, StringComparison.OrdinalIgnoreCase)) is { } existing
            ? builder.CreateResourceBuilder(existing)
            : brain.AddBlobContainer(containerName);
    }

    private static void ForwardConfiguredKeys<TResource>(
        IResourceBuilder<TResource> kernel,
        IDistributedApplicationBuilder builder,
        bool isContainer)
        where TResource : IResourceWithEnvironment
    {
        foreach (var key in ForwardedKernelKeys)
        {
            if (builder.Configuration[key] is { Length: > 0 } value)
            {
                kernel.WithEnvironment(key.Replace(":", "__"), value);
            }
        }

        if (isContainer || !builder.ExecutionContext.IsRunMode)
        {
            return;
        }

        kernel.WithEnvironment("IntoChatOS__AppHostDirectory", builder.AppHostDirectory);
        if (string.IsNullOrWhiteSpace(builder.Configuration["IntoChatOS:AspireDashboardUrl"])
            && string.IsNullOrWhiteSpace(builder.Configuration["ASPIRE_DASHBOARD_URL"])
            && string.IsNullOrWhiteSpace(builder.Configuration["DOTNET_DASHBOARD_URLS"])
            && builder.Configuration["ASPNETCORE_URLS"] is { Length: > 0 } dashboardUrls)
        {
            kernel.WithEnvironment("IntoChatOS__AspireDashboardUrl", dashboardUrls);
        }
    }

    private static IResourceBuilder<T> WithOsEnvironment<T>(this IResourceBuilder<T> resource, string key, string value) where T : IResourceWithEnvironment
        => resource.WithEnvironment(ModuleConfiguration.EnvironmentName(key), value);

    private static IResourceBuilder<T> WithModuleOverrides<T>(this IResourceBuilder<T> resource, IDistributedApplicationBuilder builder, DeploymentProfile profile) where T : IResourceWithEnvironment
    {
        foreach (var key in profile.ModuleOverrides)
        {
            resource.WithOsEnvironment(key, builder.Configuration[key]!);
        }

        return resource;
    }
}
