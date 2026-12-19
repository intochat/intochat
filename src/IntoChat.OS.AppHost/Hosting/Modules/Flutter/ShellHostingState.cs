using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Http;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal sealed class ShellHostingState(IntoChatOSBuilder brain) : IntoChatOSModuleProjection
{
    private readonly string _presenceToken = PresenceDefinesWriter.MintPresenceToken();
    private string? _presenceTokenHash;
    private string? _presenceDefinesArg;
    private IResourceBuilder<ExecutableResource>? _flutterHost;
    private IResourceBuilder<ExecutableResource>? _webClientTarget;
    private IResourceBuilder<ContainerResource>? _shellContainer;
    private string? _servedConfigPath;
    private string? _flutterWebDirectory;
    private FlutterHostKind _flutterKind;
    private IResourceBuilder<IResourceWithEndpoints>? _front;
    private EndpointReference? _firstKernel;
    private string _pendingShell = ShellNames.DefaultShellName;
    private string _pendingChat = ShellNames.DefaultChatName;

    internal string PresenceToken => _presenceToken;
    internal bool HasShellHost => _flutterHost is not null || _shellContainer is not null;
    private string PresenceTokenHash => _presenceTokenHash ??= PresenceProof.ComputeTokenHash(_presenceToken);
    private EndpointReference Kernel => _front?.GetEndpoint(_flutterKind == FlutterHostKind.Window ? "https" : ShellNames.HttpEndpointName) ?? _firstKernel!;

    internal void BindFront(IResourceBuilder<IResourceWithEndpoints> front)
    {
        _front = front;
        var wait = new WaitAnnotation(front.Resource, WaitType.WaitUntilHealthy, exitCode: 0);
        _flutterHost?.WithAnnotation(wait);
        _shellContainer?.WithAnnotation(wait);
    }

    internal void EnsureFlutterHost(FlutterHostKind kind, FlutterHostOptions options)
    {
        if (_flutterHost is not null || _shellContainer is not null)
        {
            throw new InvalidOperationException(
                $"Flutter host is already configured on brain '{brain.Name}'. Call {nameof(ShellHostingExtensions.RunDesktopApp)} or {nameof(ShellHostingExtensions.RunWebApp)} exactly once.");
        }

        var appHost = brain.ApplicationBuilder;
        var packageRoot = ResolveValidatedPackageRoot(appHost.AppHostDirectory, options.WorkingDirectory);
        var resourceName = ResolveResourceName(appHost, kind, options);
        _flutterKind = kind;
        _pendingShell = string.IsNullOrWhiteSpace(options.ShellName) ? ShellNames.DefaultShellName : options.ShellName;
        _pendingChat = string.IsNullOrWhiteSpace(options.ChatName) ? ShellNames.DefaultChatName : options.ChatName;
        if (kind == FlutterHostKind.Web && options.WebContainer)
        {
            (_shellContainer, _servedConfigPath) = WebShellEndpointBinding.CreateShellContainer(appHost, brain, packageRoot, resourceName, _presenceToken);
            return;
        }

        CreateLocalFlutterHost(appHost, kind, options, packageRoot, resourceName);
    }

    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (_shellContainer is null && _flutterHost is null)
        {
            return;
        }

        builder.WithEnvironment(PresenceProof.TokenHashEnvironmentVariable, PresenceTokenHash);
        var corsOrigin = ModuleConfiguration.EnvironmentName(KernelCorsOptions.SectionName, nameof(KernelCorsOptions.AllowedOrigin));
        if (_shellContainer is not null)
        {
            ApplyShellContainer(builder, corsOrigin);
            return;
        }

        ApplyFlutterHost(builder, corsOrigin);
    }

    internal static string ResolveFlutterWorkingDirectory(string appHostDirectory, string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.IsPathRooted(configured) ? Path.GetFullPath(configured) : Path.GetFullPath(Path.Combine(appHostDirectory, configured));
        }

        string[] packagePaths = ["ui", Path.Combine("src", "IntoChat.OS.Modules", "Google", "Flutter", "app"), Path.Combine("..", "modules", "src", "IntoChat.OS.Modules", "Google", "Flutter", "app")];
        for (var current = new DirectoryInfo(Path.GetFullPath(appHostDirectory)); current is not null; current = current.Parent)
        {
            foreach (var packagePath in packagePaths)
            {
                var candidate = Path.Combine(current.FullName, packagePath);
                if (File.Exists(Path.Combine(candidate, "pubspec.yaml")))
                {
                    return candidate;
                }
            }
        }

        throw new DirectoryNotFoundException($"No Flutter package above '{appHostDirectory}'. Expected ui/pubspec.yaml under the repository root, or pass FlutterHostOptions.WorkingDirectory.");
    }

    private void CreateLocalFlutterHost(IDistributedApplicationBuilder appHost, FlutterHostKind kind, FlutterHostOptions options, string packageRoot, string resourceName)
    {
        var launch = FlutterHostLaunch.Resolve(kind, packageRoot, options, appHost.Configuration);
        var flutterNode = brain.GetOrAddModuleNode(ShellNames.ModuleId);
        var host = appHost.AddExecutable(resourceName, launch.Command, launch.WorkingDirectory, launch.Args)
            .WithEnvironment(static context => ChildEnvironmentPolicy.ScrubObjects(context.EnvironmentVariables))
            .WithEnvironment(ShellNames.ShellEnvironmentVariable, _pendingShell)
            .WithEnvironment(ShellNames.ChatEnvironmentVariable, _pendingChat)
            .WithParentRelationship(flutterNode);

        if (kind == FlutterHostKind.Window && PresenceDefinesArg(appHost) is { } presenceDefines)
        {
            host.WithArgs(presenceDefines);
        }

        if (kind == FlutterHostKind.Web)
        {
            WebShellEndpointBinding.ConfigureDevWebHost(appHost, host, resourceName, launch.DeviceTarget, _presenceToken);
            _flutterWebDirectory = launch.WorkingDirectory;
        }

        ArmRunModeFeatures(appHost, host, kind, options, launch, packageRoot, resourceName, flutterNode);
        _flutterHost = host;
    }

    private void ArmRunModeFeatures(
        IDistributedApplicationBuilder appHost,
        IResourceBuilder<ExecutableResource> host,
        FlutterHostKind kind,
        FlutterHostOptions options,
        FlutterHostLaunch.Result launch,
        string packageRoot,
        string resourceName,
        IResourceBuilder<IntoChatOSModuleResource> flutterNode)
    {
        if (!appHost.ExecutionContext.IsRunMode)
        {
            return;
        }

        var hasVmService = !options.ReleaseBuild
            && (kind == FlutterHostKind.Window || (kind == FlutterHostKind.Web && !string.Equals(launch.DeviceTarget, ShellNames.DefaultWebDeviceTarget, StringComparison.OrdinalIgnoreCase)));
        if (hasVmService)
        {
            FlutterHotReloadWatch.Arm(appHost, host, resourceName, launch.WorkingDirectory);
        }

        _webClientTarget = FlutterClientTargets.AddExplicitClientTargets(
            appHost, packageRoot, flutterNode.Resource, resourceName, options, PresenceDefinesArg(appHost), () => _front?.GetEndpoint(ShellNames.HttpEndpointName) ?? _firstKernel);
    }

    private string? PresenceDefinesArg(IDistributedApplicationBuilder appHost)
        => appHost.ExecutionContext.IsRunMode ? _presenceDefinesArg ??= PresenceDefinesWriter.WritePresenceDefinesArg(appHost, _presenceToken) : null;

    private static string ResolveValidatedPackageRoot(string appHostDirectory, string? configured)
    {
        var packageRoot = ResolveFlutterWorkingDirectory(appHostDirectory, configured);
        return Directory.Exists(packageRoot) && File.Exists(Path.Combine(packageRoot, "pubspec.yaml"))
            ? packageRoot
            : throw new InvalidOperationException($"Flutter host package was not found at '{packageRoot}'. Pass FlutterHostOptions.WorkingDirectory or place ui in the repo.");
    }

    private static string ResolveResourceName(IDistributedApplicationBuilder appHost, FlutterHostKind kind, FlutterHostOptions options)
        => string.IsNullOrWhiteSpace(options.ResourceName)
            ? ResourceNames.Pick(appHost, kind == FlutterHostKind.Web ? ShellNames.WebResourceName : ShellNames.DesktopResourceName, ShellNames.LegacyResourceName)
            : options.ResourceName;

    private void ApplyShellContainer<TResource>(IResourceBuilder<TResource> builder, string corsOrigin) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        builder.WithEnvironment(corsOrigin, _shellContainer!.GetEndpoint(ShellNames.HttpEndpointName));
        if (_firstKernel is not null)
        {
            return;
        }

        _firstKernel = builder.GetEndpoint(ShellNames.HttpEndpointName);
        var (container, configPath, shellName, chatName) = (_shellContainer!, _servedConfigPath!, _pendingShell, _pendingChat);
        container
            .WithEnvironment(context => context.EnvironmentVariables["INTOCHATOS_KERNEL_UPSTREAM"] = Kernel)
            .WithAnnotation(new WaitAnnotation(builder.Resource, WaitType.WaitUntilHealthy, exitCode: 0))
            .OnBeforeResourceStarted((_, _, ct) => File.WriteAllTextAsync(configPath, ShellServedConfig.Payload("", shellName, chatName), ct));
    }

    private void ApplyFlutterHost<TResource>(IResourceBuilder<TResource> builder, string corsOrigin) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        var host = _flutterHost!;
        if (_flutterKind == FlutterHostKind.Web)
        {
            builder.WithEnvironment(corsOrigin, host.GetEndpoint(ShellNames.HttpEndpointName));
        }
        else if (_webClientTarget is not null)
        {
            builder.WithEnvironment(corsOrigin, _webClientTarget.GetEndpoint(ShellNames.HttpEndpointName));
        }

        if (_firstKernel is not null)
        {
            return;
        }

        _firstKernel = builder.GetEndpoint(ShellNames.HttpEndpointName);
        host
            .WithEnvironment(context => context.EnvironmentVariables[ShellNames.UIBaseEnvironmentVariable] = Kernel)
            .WithAnnotation(new WaitAnnotation(builder.Resource, WaitType.WaitUntilHealthy, exitCode: 0));
        if (_flutterKind == FlutterHostKind.Web)
        {
            var (configPath, shellName, chatName) = (Path.Combine(_flutterWebDirectory!, "web", "config.json"), _pendingShell, _pendingChat);
            host.OnBeforeResourceStarted((_, _, ct) => File.WriteAllTextAsync(configPath, ShellServedConfig.Payload(Kernel.Url, shellName, chatName), ct));
        }
    }
}
