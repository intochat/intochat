using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using DigitalBrain.Modules.Configuration;
using IntoChat.Aspire;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Devices.Aspire.Hosting;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Aspire.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Microsoft.Orleans;

namespace IntoChat.OS.Aspire.Hosting;

// The developer deployment's resources: the kernel (one runtime per instance), the MCP host, their fronts and the shell.
public static class OperatingSystemHosting
{
    // Settings the kernel reads that only the AppHost's configuration may carry; forwarded when set.
    private static readonly string[] ForwardedKernelKeys =
    [
        IntoChatOSNames.CustodyConfigurationKey,
        IntoChatOSNames.ConfiguredCustodyAcknowledgedConfigurationKey,
        IntoChatOSNames.BrainStorageWriteFormatConfigurationKey,
        "IntoChatOS:AspireDashboardUrl",
        "ASPIRE_DASHBOARD_URL",
        "DOTNET_DASHBOARD_URLS",
        "ASPIRE_DASHBOARD_MCP_ENDPOINT_URL",
        "ASPIRE_DASHBOARD_MCP_API_KEY",
    ];

    public static IntoChatOSBuilder AddIntoChatOS(
        this IDistributedApplicationBuilder builder,
        string name,
        IntoChatOSHostingOptions? hosting = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var profile = DeploymentProfile.From(builder);
        var os = builder.AddIntoChatOSBrain(name, hosting ?? IntoChatOSHostingOptions.Named(builder.Configuration, "os"));
        os.Profile = profile;
        os = os
            .WithHosting<OrleansModuleHosting, OrleansOptions>(profile.Orleans)
            .WithHosting<AspireModuleHosting>()
            .WithHttpIdentity();
        // One desktop shell per AppHost: its debug ports are fixed, so only the first brain hosts it.
        return profile.ShellEnabled && os.ShowsShortNames
            ? os.WithHosting<FlutterModuleHosting, FlutterModuleOptions>(flutter => flutter.RunDesktopApp())
            : os;
    }

    // When set to a prebuilt IntoChat.OS.Kernel executable (or .dll), AddKernel launches it directly via AddExecutable
    // instead of invoking `dotnet build` / `dotnet run` through AddDotnetProject.
    public const string KernelBinaryConfigurationKey = "IntoChatOS:KernelBinary";
    public const string KernelBinaryEnvironmentVariable = "INTOCHATOS__KERNEL_BINARY";

    public static IResourceBuilder<IResourceWithEndpoints>[] AddKernel(this IntoChatOSBuilder os, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        var profile = os.Profile
            ?? throw new InvalidOperationException("AddKernel needs the deployment from builder.AddIntoChatOS(name).");

        var builder = os.ApplicationBuilder;
        // The Aspire bridge masks every presence token this AppHost can reach (shell, config, token file, environment) in
        // everything it sends a kernel, whatever shape it is printed in.
        AspireBridgeSecrets.Of(builder.Services).AddSource(() => DevicesHostingExtensions.PresenceTokens(os));
        // Cookie keys persist in the Azurite blob container on cloud; a local run keeps them in the default key ring.
        var cookieProtection = profile.Cloud ? os.AddBlobContainer(os.Identity!.ProtectionContainerName) : null;
        var kernelBinary = builder.ExecutionContext.IsRunMode ? ResolvePrebuiltKernelBinary(builder) : null;
        var silos = ResourceNames.OsInstances(builder, AspireModuleHosting.Instances).Select(name =>
            kernelBinary is not null
                ? Primary(AddKernelExecutable(builder, name, kernelBinary, projectPath).WithIconName(ResourceNames.OsIcon))
                : Primary(AspireModuleHosting.OnDynamicPorts(builder.AddDotnetProject(name, projectPath)).WithIconName(ResourceNames.OsIcon))).ToArray();
        if (profile.FrontEnabled)
        {
            var front = AspireModuleHosting.AddFront(builder, ResourceNames.OsFrontFor(builder), ResourceNames.OsRoleFor(builder), profile.UiPort, silos.Select(silo => silo.GetEndpoint("https")));
            front.WithIconName(ResourceNames.OsGatewayIcon);
            os.WithShellFront(builder.CreateResourceBuilder<IResourceWithEndpoints>(front.Resource));
        }
        return silos;

        // Allocate Orleans ports after the brain reference so isolated AppHosts can run side by side.
        IResourceBuilder<IResourceWithEndpoints> Primary<T>(IResourceBuilder<T> silo) where T : IResourceWithEnvironment, IResourceWithEndpoints, IResourceWithWaitSupport, IResourceWithArgs
        {
            // TLS negotiates HTTP/2 for the native shell through YARP, while HTTP remains for health and sandbox callbacks.
            // Projects and AddKernelExecutable compose ASPNETCORE_URLS from endpoints; an explicit port variable would bind
            // all interfaces and trip OpenPostureLoopback on local runs.
            silo.WithHttpsEndpoint(name: "https", env: silo.Resource is ProjectResource or DotnetProjectResource or ExecutableResource ? null : "ASPNETCORE_HTTPS_PORTS", isProxied: true);
#pragma warning disable ASPIRECERTIFICATES001
            silo.WithHttpsDeveloperCertificate();
#pragma warning restore ASPIRECERTIFICATES001
            // Links from the dashboard to DevUI and Orleans Dashboard on the kernel's loopback endpoint. A URL carries no
            // credential: DevUI and the Orleans Dashboard admit a signed-in caller only, so on an Open-posture run the kernel's
            // "Open DevUI" and "Open Orleans Dashboard" commands sign in with a single-use ticket (KernelPageCommands).
            silo.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/devui/", DisplayText = "DevUI" });
            silo.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/orleans/", DisplayText = "Orleans Dashboard" });
            silo.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/relate/", DisplayText = "RelateDB Studio" });
            silo.WithSignedInPageCommands(os);
            // A local kernel may inspect this checkout as the "os" repository; a cloud one never learns where it is.
            if (!profile.Cloud)
            {
                ProjectLocalCheckout(silo, builder);
            }
            // One encrypted local brain store for this deployment.
            silo.WithReference(os)
                .WithOsEnvironment(IntoChatOSNames.TopologyKey, profile.Topology)
                .WithOsEnvironment(IntoChatOSNames.HomeKey, KernelHome(os, profile))
                .WithOsEnvironment(ModuleConfiguration.ConnectionsPublicOriginKey, $"http://localhost:{profile.UiPort}")
                .WithModuleOverrides(builder, profile)
                .WithHttpHealthCheck("/health", endpointName: "http");
            if (profile.UsesDevice && os.Modules.Contains("devices", StringComparer.OrdinalIgnoreCase))
            {
                silo.WithInstallModelCommand(os);
            }
            if (cookieProtection is not null) { silo.WaitFor(cookieProtection); }
            foreach (var key in ForwardedKernelKeys)
            {
                if (builder.Configuration[key] is { Length: > 0 } value) { silo.WithEnvironment(key.Replace(":", "__"), value); }
            }
            if (builder.ExecutionContext.IsRunMode)
            {
                silo.WithEnvironment("IntoChatOS__AppHostDirectory", builder.AppHostDirectory);
            }
            // launchSettings.json sets applicationUrl -> ASPNETCORE_URLS on the AppHost (not DOTNET_DASHBOARD_URLS).
            // Forward it as IntoChatOS__AspireDashboardUrl when no explicit dashboard URL was configured.
            if (builder.ExecutionContext.IsRunMode
                && string.IsNullOrWhiteSpace(builder.Configuration["IntoChatOS:AspireDashboardUrl"])
                && string.IsNullOrWhiteSpace(builder.Configuration["ASPIRE_DASHBOARD_URL"])
                && string.IsNullOrWhiteSpace(builder.Configuration["DOTNET_DASHBOARD_URLS"])
                && builder.Configuration["ASPNETCORE_URLS"] is { Length: > 0 } dashboardUrls)
            {
                silo.WithEnvironment("IntoChatOS__AspireDashboardUrl", dashboardUrls);
            }
            silo.WithAllocatedOrleansPorts();
            return builder.CreateResourceBuilder<IResourceWithEndpoints>(silo.Resource);
        }
    }

    // A brain's store is sealed with that brain's master key, so two brains must never share a home: the first brain keeps the
    // deployment home, a later one (the cloud's control plane beside the OS) gets a folder of its own inside it. Local runs
    // only: a published kernel keeps the home it was deployed with, so its stored state never moves.
    internal static string KernelHome(IntoChatOSBuilder os, DeploymentProfile profile)
        => os.ShowsShortNames || !os.ApplicationBuilder.ExecutionContext.IsRunMode ? profile.Home : Path.Combine(profile.Home, os.Name);

    private static IResourceBuilder<ExecutableResource> AddKernelExecutable(
        IDistributedApplicationBuilder builder,
        string name,
        string kernelBinary,
        string projectPath)
    {
        var binaryDir = Path.GetDirectoryName(kernelBinary)
            ?? throw new InvalidOperationException($"Prebuilt kernel binary '{kernelBinary}' has no parent directory.");
        var exec = kernelBinary.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? builder.AddExecutable(name, "dotnet", binaryDir, kernelBinary)
            : builder.AddExecutable(name, kernelBinary, binaryDir);
        AspireModuleHosting.OnDynamicPorts(exec);

        var projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath, builder.AppHostDirectory));
        var contentRoot = !string.IsNullOrWhiteSpace(projectDir) && Directory.Exists(projectDir)
            ? projectDir
            : binaryDir;
        exec.WithEnvironment(AspireModuleHosting.AspNetCoreContentRoot, contentRoot)
            .WithEnvironment(AspireModuleHosting.DotnetContentRoot, contentRoot)
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
            .WithEnvironment("DOTNET_ENVIRONMENT", builder.Environment.EnvironmentName)
            .WithEnvironment(context =>
            {
                var http = exec.GetEndpoint("http");
                var https = exec.GetEndpoint("https");
                context.EnvironmentVariables["ASPNETCORE_URLS"] =
                    ReferenceExpression.Create($"http://localhost:{http.Property(EndpointProperty.TargetPort)};https://localhost:{https.Property(EndpointProperty.TargetPort)}");
            });
        return exec;
    }

    private static string? ResolvePrebuiltKernelBinary(IDistributedApplicationBuilder builder)
    {
        var configured = builder.Configuration[KernelBinaryConfigurationKey]
            ?? builder.Configuration["IntoChatOS:KERNEL_BINARY"]
            ?? Environment.GetEnvironmentVariable(KernelBinaryEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        var fullPath = Path.IsPathRooted(configured)
            ? Path.GetFullPath(configured)
            : Path.GetFullPath(configured, builder.AppHostDirectory);
        if (!File.Exists(fullPath) && !Path.IsPathRooted(configured))
        {
            var fromCwd = Path.GetFullPath(configured);
            if (File.Exists(fromCwd))
            {
                fullPath = fromCwd;
            }
        }
        return File.Exists(fullPath)
            ? fullPath
            : throw new FileNotFoundException(
                $"Configured prebuilt kernel binary '{configured}' was not found (checked '{fullPath}').",
                fullPath);
    }

    /// <summary>
    /// Adds the unmodified IntoChat OS container (<c>ghcr.io/intochat/os</c>) to the cluster so external hosts
    /// or Dockerized apps can run alongside the containerized OS kernel without needing the <c>intochat</c> source tree.
    /// </summary>
    public static IResourceBuilder<ContainerResource> AddKernelContainer(
        this IntoChatOSBuilder os,
        string image = "ghcr.io/intochat/os",
        string tag = "latest",
        string name = "OperatingSystem-container")
    {
        ArgumentNullException.ThrowIfNull(os);
        var profile = os.Profile
            ?? throw new InvalidOperationException("AddKernelContainer needs the deployment from builder.AddIntoChatOS(name).");

        var builder = os.ApplicationBuilder;
        var cookieProtection = profile.Cloud ? os.AddBlobContainer(os.Identity!.ProtectionContainerName) : null;
        var container = builder.AddIntoChatOSContainer(name, image, tag)
            .WithReference(os)
            .WithOsEnvironment(IntoChatOSNames.TopologyKey, profile.Topology)
            .WithOsEnvironment(IntoChatOSNames.HomeKey, "/data/home")
            .WithOsEnvironment(ModuleConfiguration.ConnectionsPublicOriginKey, $"http://localhost:{profile.UiPort}")
            .WithModuleOverrides(builder, profile)
            .WithAllocatedOrleansPorts();
        if (cookieProtection is not null) { container.WaitFor(cookieProtection); }
        foreach (var key in ForwardedKernelKeys)
        {
            if (builder.Configuration[key] is { Length: > 0 } value) { container.WithEnvironment(key.Replace(":", "__"), value); }
        }
        return container;
    }

    private static IResourceBuilder<T> WithOsEnvironment<T>(this IResourceBuilder<T> resource, string key, string value) where T : IResourceWithEnvironment
        => resource.WithEnvironment(ModuleConfiguration.EnvironmentName(key), value);

    // The kernel and MCP apply the topology's module defaults themselves; only the AppHost's explicit overrides cross over.
    private static IResourceBuilder<T> WithModuleOverrides<T>(this IResourceBuilder<T> resource, IDistributedApplicationBuilder builder, DeploymentProfile profile) where T : IResourceWithEnvironment
    {
        foreach (var key in profile.ModuleOverrides) { resource.WithOsEnvironment(key, builder.Configuration[key]!); }
        return resource;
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

        var dir = new DirectoryInfo(Path.GetFullPath(startDirectory));
        while (dir is not null)
        {
            var gitMarker = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(gitMarker) || File.Exists(gitMarker))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
