using IntoChat.Release.Hosting;

namespace IntoChat.Aspire.Hosting;

public static class KernelExecutableHosting
{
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

        var effectiveName = name ?? ResourceNames.OsInstances(builder, KernelGatewayHosting.ResolveKernelInstances(builder.Configuration))[0];
        var repoRoot = OperatingSystemHosting.FindCheckoutRoot(builder.AppHostDirectory)
            ?? Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
        var kernelBinary = builder.ExecutionContext.IsRunMode ? ResolvePrebuiltKernelBinary(builder, effectiveName, repoRoot) : null;
        var kernel = kernelBinary is not null
            ? AddKernelExecutable(builder, effectiveName, kernelBinary, projectPath, repoRoot)
            : builder.CreateResourceBuilder<ExecutableResource>(
                KernelGatewayHosting.OnDynamicPorts(builder.AddDotnetProject(effectiveName, projectPath)).Resource);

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

        var names = ResourceNames.OsInstances(builder, instances ?? KernelGatewayHosting.ResolveKernelInstances(builder.Configuration));
        return [.. names.Select(instanceName => builder.AddIntoChatKernel(os, projectPath, instanceName, options))];
    }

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

    internal static string KernelHome(IntoChatOSBuilder os, DeploymentProfile profile)
        => profile.Home.IsInMemory || os.ShowsShortNames || !os.ApplicationBuilder.ExecutionContext.IsRunMode
            ? profile.Home.ForChildProcess
            : Path.Combine(profile.Home.RootPath, os.Name);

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
        var workingDir = Directory.Exists(StagedKernelStore.StagedRoot(repoRoot)) ? StagedKernelStore.StagedRoot(repoRoot) : binaryDir;
        var command = initialBinary.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? "dotnet"
            : OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var exec = builder.AddExecutable(name, command, workingDir);
        exec.WithArgs(context => PopulateKernelArgs(context, repoRoot, name, kernelBinary));
        KernelGatewayHosting.OnDynamicPorts(exec);
        ConfigureKernelEnvironment(builder, exec, projectPath, binaryDir);
        return exec;
    }

    private static void PopulateKernelArgs(CommandLineArgsCallbackContext context, string repoRoot, string name, string kernelBinary)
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
    }

    private static void ConfigureKernelEnvironment(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<ExecutableResource> exec,
        string projectPath,
        string binaryDir)
    {
        var projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath, builder.AppHostDirectory));
        var contentRoot = !string.IsNullOrWhiteSpace(projectDir) && Directory.Exists(projectDir) ? projectDir : binaryDir;
        exec.WithEnvironment(KernelGatewayHosting.AspNetCoreContentRoot, contentRoot)
            .WithEnvironment(KernelGatewayHosting.DotnetContentRoot, contentRoot)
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
    }

    private static string? ResolvePrebuiltKernelBinary(IDistributedApplicationBuilder builder, string effectiveName, string repoRoot)
    {
        var instanceBinary = builder.Configuration[$"IntoChatOS:Kernel:Instances:{effectiveName}:Binary"];
        var configured = !string.IsNullOrWhiteSpace(instanceBinary)
            ? instanceBinary
            : builder.Configuration[OperatingSystemHosting.KernelBinaryConfigurationKey]
                ?? builder.Configuration["IntoChatOS:KERNEL_BINARY"]
                ?? Environment.GetEnvironmentVariable(OperatingSystemHosting.KernelBinaryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return ResolveConfiguredBinaryPath(builder.AppHostDirectory, configured, effectiveName);
        }

        var disableShadow = string.Equals(builder.Configuration["IntoChatOS:Kernel:DisableShadow"], "true", StringComparison.OrdinalIgnoreCase);
        var freshBuildDir = !disableShadow
            ? (StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot, "Debug") ?? StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot, "Release"))
            : null;
        var freshBuildBinary = freshBuildDir is not null ? StagedKernelStore.FindKernelEntryBinary(freshBuildDir) : null;

        if (StagedKernelStore.TryResolveInstanceBinary(repoRoot, effectiveName, out var stagedBinary))
        {
            if (builder.ExecutionContext.IsRunMode
                && freshBuildDir is not null
                && freshBuildBinary is not null
                && File.GetLastWriteTimeUtc(freshBuildBinary) > File.GetLastWriteTimeUtc(stagedBinary))
            {
                var refreshed = StagedKernelStore.StageBuildOutputShadow(repoRoot, freshBuildDir);
                var rev = $"dev-{StagedKernelStore.ComputeBuildFingerprint(freshBuildBinary)}";
                _ = StagedKernelStore.UpdateInstancePointer(repoRoot, effectiveName, rev, refreshed);
                return refreshed;
            }

            return stagedBinary;
        }

        return freshBuildDir is not null
            ? StagedKernelStore.StageBuildOutputShadow(repoRoot, freshBuildDir)
            : null;
    }

    private static string ResolveConfiguredBinaryPath(string appHostDirectory, string configured, string effectiveName)
    {
        var substituted = configured.Replace("{instance}", effectiveName, StringComparison.OrdinalIgnoreCase);
        var fullPath = Path.IsPathRooted(substituted) ? Path.GetFullPath(substituted) : Path.GetFullPath(substituted, appHostDirectory);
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
            : throw new FileNotFoundException($"Configured prebuilt kernel binary '{substituted}' was not found (checked '{fullPath}').", fullPath);
    }
}
