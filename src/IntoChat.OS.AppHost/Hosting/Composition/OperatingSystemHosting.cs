using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Yarp;
using DigitalBrain.Modules.Configuration;
using IntoChat.Aspire;
using IntoChat.Aspire.Hosting;
using IntoChat.Mesh.Hosting;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Devices.Aspire.Hosting;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Aspire.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Microsoft.Orleans;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>Optional overrides when wiring an IntoChat OS kernel resource via <see cref="OperatingSystemHosting.WithIntoChatKernel{TResource}"/>.</summary>
public sealed class IntoChatKernelOptions
{
    public string? HomeOverride { get; set; }
}

// The developer deployment's resources: the kernel (one runtime per instance), the gateway front, and the shell.
public static class OperatingSystemHosting
{
    // Settings the kernel reads that only the AppHost's configuration may carry; forwarded when set.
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

    public static IResourceBuilder<IntoChatOSResource> AddIntoChatOS(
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
            .WithHosting<MeshModuleHosting>()
            .WithHttpIdentity();
        // One desktop shell per AppHost: its debug ports are fixed, so only the first brain hosts it.
        if (profile.ShellEnabled && os.ShowsShortNames)
        {
            os = os.WithHosting<FlutterModuleHosting, FlutterModuleOptions>(flutter => flutter.RunDesktopApp());
        }

        return os.Resource;
    }

    // When set to a prebuilt IntoChat.OS.Kernel executable (or .dll), AddIntoChatKernel launches it directly via AddExecutable
    // instead of invoking `dotnet build` / `dotnet run` through AddDotnetProject.
    public const string KernelBinaryConfigurationKey = "IntoChatOS:KernelBinary";
    public const string KernelBinaryEnvironmentVariable = "INTOCHATOS__KERNEL_BINARY";

    public static IResourceBuilder<TResource> WithIntoChatKernel<TResource>(
        this IResourceBuilder<TResource> kernel,
        IResourceBuilder<IntoChatOSResource> os,
        IntoChatKernelOptions? options = null)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(os);

        var brain = os.Resource.Composition;
        var profile = brain.Profile
            ?? throw new InvalidOperationException("WithIntoChatKernel needs the deployment from builder.AddIntoChatOS(name).");

        var builder = brain.ApplicationBuilder;
        // The Aspire bridge masks every presence token this AppHost can reach (shell, config, token file, environment) in
        // everything it sends a kernel, whatever shape it is printed in.
        AspireBridgeSecrets.Of(builder.Services).AddSource(() => DevicesHostingExtensions.PresenceTokens(brain));

        // Cookie keys persist in the Azurite blob container on cloud; a local run keeps them in the default key ring.
        var cookieProtection = profile.Cloud ? EnsureCookieProtectionContainer(builder, brain) : null;

        var isContainer = kernel.Resource is ContainerResource;
        if (!isContainer)
        {
            // TLS negotiates HTTP/2 for the native shell through YARP, while HTTP remains for health and sandbox callbacks.
            // Projects and AddKernelExecutable compose ASPNETCORE_URLS from endpoints; an explicit port variable would bind
            // all interfaces and trip OpenPostureLoopback on local runs.
            kernel.WithHttpsEndpoint(
                name: "https",
                env: kernel.Resource is ProjectResource or DotnetProjectResource or ExecutableResource ? null : "ASPNETCORE_HTTPS_PORTS",
                isProxied: true);
            if (kernel.Resource is ExecutableResource executable)
            {
#pragma warning disable ASPIRECERTIFICATES001
                builder.CreateResourceBuilder(executable).WithHttpsDeveloperCertificate();
#pragma warning restore ASPIRECERTIFICATES001
            }
            // Links from the dashboard to DevUI and Orleans Dashboard on the kernel's loopback endpoint. A URL carries no
            // credential: DevUI and the Orleans Dashboard admit a signed-in caller only, so on an Open-posture run the kernel's
            // "Open DevUI" and "Open Orleans Dashboard" commands sign in with a single-use ticket (KernelPageCommands).
            kernel.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/devui/", DisplayText = "DevUI" });
            kernel.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/orleans/", DisplayText = "Orleans Dashboard" });
            kernel.WithUrlForEndpoint("http", static _ => new ResourceUrlAnnotation { Url = "/relate/", DisplayText = "RelateDB Studio" });
            kernel.WithSignedInPageCommands(brain);
            // A local kernel may inspect this checkout as the "os" repository; a cloud one never learns where it is.
            if (!profile.Cloud)
            {
                ProjectLocalCheckout(kernel, builder);
            }
        }

        var home = options?.HomeOverride ?? (isContainer ? "/data/home" : KernelHome(brain, profile));
        // One encrypted local brain store for this deployment.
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

        foreach (var key in ForwardedKernelKeys)
        {
            if (builder.Configuration[key] is { Length: > 0 } value)
            {
                kernel.WithEnvironment(key.Replace(":", "__"), value);
            }
        }

        if (!isContainer && builder.ExecutionContext.IsRunMode)
        {
            kernel.WithEnvironment("IntoChatOS__AppHostDirectory", builder.AppHostDirectory);
            // launchSettings.json sets applicationUrl -> ASPNETCORE_URLS on the AppHost (not DOTNET_DASHBOARD_URLS).
            // Forward it as IntoChatOS__AspireDashboardUrl when no explicit dashboard URL was configured.
            if (string.IsNullOrWhiteSpace(builder.Configuration["IntoChatOS:AspireDashboardUrl"])
                && string.IsNullOrWhiteSpace(builder.Configuration["ASPIRE_DASHBOARD_URL"])
                && string.IsNullOrWhiteSpace(builder.Configuration["DOTNET_DASHBOARD_URLS"])
                && builder.Configuration["ASPNETCORE_URLS"] is { Length: > 0 } dashboardUrls)
            {
                kernel.WithEnvironment("IntoChatOS__AspireDashboardUrl", dashboardUrls);
            }
        }

        // Allocate Orleans ports after the brain reference so isolated AppHosts can run side by side.
        kernel.WithAllocatedOrleansPorts();
        return kernel;
    }

    public static IResourceBuilder<ExecutableResource> AddIntoChatKernel(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<IntoChatOSResource> os,
        string projectPath,
        string? name = null,
        IntoChatKernelOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(os);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        _ = os.Resource.Composition.Profile
            ?? throw new InvalidOperationException("AddIntoChatKernel needs the deployment from builder.AddIntoChatOS(name).");

        var effectiveName = name ?? ResourceNames.OsInstances(builder, AspireModuleHosting.ResolveKernelInstances(builder.Configuration))[0];
        var repoRoot = FindCheckoutRoot(builder.AppHostDirectory)
            ?? Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
        var kernelBinary = builder.ExecutionContext.IsRunMode ? ResolvePrebuiltKernelBinary(builder, effectiveName, repoRoot) : null;
        var kernel = kernelBinary is not null
            ? AddKernelExecutable(builder, effectiveName, kernelBinary, projectPath, repoRoot)
            : builder.CreateResourceBuilder<ExecutableResource>(
                AspireModuleHosting.OnDynamicPorts(builder.AddDotnetProject(effectiveName, projectPath)).Resource);

        return kernel
            .WithIconName(ResourceNames.OsIcon)
            .WithEnvironment("IntoChatOS__Kernel__Instance", effectiveName)
            .WithIntoChatKernel(os, options);
    }

    public static IReadOnlyList<IResourceBuilder<ExecutableResource>> AddIntoChatKernelCluster(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<IntoChatOSResource> os,
        string projectPath,
        IReadOnlyList<string>? instances = null,
        IntoChatKernelOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(os);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        _ = os.Resource.Composition.Profile
            ?? throw new InvalidOperationException("AddIntoChatKernelCluster needs the deployment from builder.AddIntoChatOS(name).");

        var names = ResourceNames.OsInstances(builder, instances ?? AspireModuleHosting.ResolveKernelInstances(builder.Configuration));
        return [.. names.Select(instanceName => builder.AddIntoChatKernel(os, projectPath, instanceName, options))];
    }

    /// <summary>
    /// Adds the unmodified IntoChat OS container (<c>ghcr.io/intochat/os</c>) to the cluster so external hosts
    /// or Dockerized apps can run alongside the containerized OS kernel without needing the <c>intochat</c> source tree.
    /// </summary>
    public static IResourceBuilder<ContainerResource> AddIntoChatKernelContainer(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<IntoChatOSResource> os,
        string image = "ghcr.io/intochat/os",
        string tag = "latest",
        string name = "OperatingSystem-container",
        IntoChatKernelOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(os);
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        _ = os.Resource.Composition.Profile
            ?? throw new InvalidOperationException("AddIntoChatKernelContainer needs the deployment from builder.AddIntoChatOS(name).");

        return builder.AddIntoChatOSContainer(name, image, tag)
            .WithIconName(ResourceNames.OsIcon)
            .WithIntoChatKernel(os, options);
    }

    public static IResourceBuilder<YarpResource>? AddIntoChatGateway(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<IntoChatOSResource> os,
        params IResourceBuilder<IResourceWithEndpoints>[] kernels)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(kernels);

        var brain = os.Resource.Composition;
        var profile = brain.Profile
            ?? throw new InvalidOperationException("AddIntoChatGateway needs the deployment from builder.AddIntoChatOS(name).");

        if (!profile.FrontEnabled || kernels.Length == 0)
        {
            return null;
        }

        var front = AspireModuleHosting.AddFront(
            builder,
            ResourceNames.OsFrontFor(builder),
            ResourceNames.OsRoleFor(builder),
            profile.UiPort,
            kernels.Select(kernel => kernel.GetEndpoint("https")));
        front.WithIconName(ResourceNames.OsGatewayIcon);
        if (builder.ExecutionContext.IsRunMode)
        {
            front.WithRollKernelCommand(builder, [.. kernels.Select(static k => k.Resource.Name)]);
        }
        os.WithShellFront(builder.CreateResourceBuilder<IResourceWithEndpoints>(front.Resource));
        return front;
    }

    private static IResourceBuilder<AzureBlobStorageContainerResource> EnsureCookieProtectionContainer(
        IDistributedApplicationBuilder builder,
        IntoChatOSBuilder brain)
    {
        var containerName = brain.Identity!.ProtectionContainerName;
        var resourceName = brain.ResourceName(containerName);
        if (builder.Resources.OfType<AzureBlobStorageContainerResource>()
            .FirstOrDefault(r => string.Equals(r.Name, resourceName, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            return builder.CreateResourceBuilder(existing);
        }

        return brain.AddBlobContainer(containerName);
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
        string projectPath,
        string repoRoot)
    {
        var initialBinary = StagedKernelStore.ResolveInstanceBinaryOrFallback(repoRoot, name, kernelBinary);
        var binaryDir = Path.GetDirectoryName(initialBinary)
            ?? throw new InvalidOperationException($"Prebuilt kernel binary '{initialBinary}' has no parent directory.");
        var isDotnetAssembly = initialBinary.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        // Use a stable working directory when running a staged binary so restarts after pointer updates/rollbacks
        // never fail because an old revision folder is locked or pruned.
        var workingDir = Directory.Exists(StagedKernelStore.StagedRoot(repoRoot))
            ? StagedKernelStore.StagedRoot(repoRoot)
            : binaryDir;
        var exec = isDotnetAssembly
            ? builder.AddExecutable(name, "dotnet", workingDir)
            : builder.AddExecutable(
                name,
                OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh",
                workingDir);
        exec.WithArgs(context =>
        {
            var trailing = context.Args.ToArray();
            context.Args.Clear();
            var resolved = StagedKernelStore.ResolveInstanceBinaryOrFallback(repoRoot, name, kernelBinary);
            if (resolved.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                context.Args.Add(resolved);
            }
            else if (OperatingSystem.IsWindows())
            {
                context.Args.Add("/d");
                context.Args.Add("/c");
                context.Args.Add(resolved);
            }
            else
            {
                context.Args.Add("-c");
                context.Args.Add("exec \"$@\"");
                context.Args.Add("sh");
                context.Args.Add(resolved);
            }

            foreach (var arg in trailing)
            {
                context.Args.Add(arg);
            }
        });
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
            })
            .WithOtlpExporter();
        return exec;
    }

    private static string? ResolvePrebuiltKernelBinary(
        IDistributedApplicationBuilder builder,
        string effectiveName,
        string repoRoot)
    {
        var instanceBinary = builder.Configuration[$"IntoChatOS:Kernel:Instances:{effectiveName}:Binary"];
        var configured = !string.IsNullOrWhiteSpace(instanceBinary)
            ? instanceBinary
            : builder.Configuration[KernelBinaryConfigurationKey]
                ?? builder.Configuration["IntoChatOS:KERNEL_BINARY"]
                ?? Environment.GetEnvironmentVariable(KernelBinaryEnvironmentVariable);

        if (!string.IsNullOrWhiteSpace(configured))
        {
            var substituted = configured.Replace("{instance}", effectiveName, StringComparison.OrdinalIgnoreCase);
            var fullPath = Path.IsPathRooted(substituted)
                ? Path.GetFullPath(substituted)
                : Path.GetFullPath(substituted, builder.AppHostDirectory);
            if (!File.Exists(fullPath) && !Path.IsPathRooted(substituted))
            {
                var fromCwd = Path.GetFullPath(substituted);
                if (File.Exists(fromCwd))
                {
                    fullPath = fromCwd;
                }
            }
            return File.Exists(fullPath)
                ? fullPath
                : throw new FileNotFoundException(
                    $"Configured prebuilt kernel binary '{substituted}' was not found (checked '{fullPath}').",
                    fullPath);
        }

        if (StagedKernelStore.TryResolveInstanceBinary(repoRoot, effectiveName, out var stagedBinary))
        {
            return stagedBinary;
        }

        // Zero-lock shadow execution: when a prebuilt kernel output exists under artifacts/bin/IntoChat.OS.Kernel/,
        // stage it into an immutable content-fingerprinted shadow folder under artifacts/staged-kernel/rev-<hash>/
        // so live os-a/os-b replicas never hold Windows MSB3027 locks on artifacts/bin/ during `dotnet build`.
        var disableShadow = string.Equals(
            builder.Configuration["IntoChatOS:Kernel:DisableShadow"],
            "true",
            StringComparison.OrdinalIgnoreCase);
        if (!disableShadow && StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot, "Debug") is { } buildOutputDir)
        {
            return StagedKernelStore.StageBuildOutputShadow(repoRoot, buildOutputDir);
        }

        return null;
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
