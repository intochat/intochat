using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Boot.Contracts;
using IntoChat.Host.Execution;
using IntoChat.Software.IntoChat.Ui;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

public static class UiDevHosting
{
    public const string UIBaseEnvironmentVariable = "INTOCHATOS_UI_BASE";
    public const string FlutterCommandEnvironmentVariable = "FLUTTER_COMMAND";

    public static string CurrentHostDeviceTarget =>
        OperatingSystem.IsMacOS() ? "macos"
        : OperatingSystem.IsLinux() ? "linux"
        : "windows";

    public static IntoChatOSBuilder AddDevUi(this IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        if (!brain.ApplicationBuilder.ExecutionContext.IsRunMode)
        {
            return brain;
        }

        brain.GetOrAddState(static b => new UiDevState(b), out _).EnsureUi();
        return brain;
    }

    public static IntoChatOSBuilder WithUiFront(this IntoChatOSBuilder brain, IResourceBuilder<IResourceWithEndpoints> front)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(front);
        brain.GetOrAddState(static b => new UiDevState(b), out _).BindFront(front);
        return brain;
    }

    public static IResourceBuilder<IntoChatOSResource> WithUiFront(
        this IResourceBuilder<IntoChatOSResource> os,
        IResourceBuilder<IResourceWithEndpoints> front)
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithUiFront(front);
        return os;
    }

    internal static string? TryGetPresenceToken(IntoChatOSBuilder? brain)
        => brain is not null && brain.TryGetState<UiDevState>(out var state) && state.HasUiHost
            ? state.PresenceToken
            : null;

    internal static string ResolveUiDirectory(string appHostDirectory, string? configured = null)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.IsPathRooted(configured)
                ? Path.GetFullPath(configured)
                : Path.GetFullPath(Path.Combine(appHostDirectory, configured));
        }

        for (var current = new DirectoryInfo(Path.GetFullPath(appHostDirectory)); current is not null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "ui");
            if (File.Exists(Path.Combine(candidate, "pubspec.yaml")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException($"No UI package found above '{appHostDirectory}'. Expected ui/pubspec.yaml under the repository root.");
    }

    internal static string ResolveFlutterCommand(IConfiguration? configuration = null)
    {
        var configured = configuration?["IntoChatOS:Modules:ui:Hosting:FlutterCommand"]
            ?? configuration?["IntoChatOS:Modules:flutter:Hosting:FlutterCommand"]
            ?? Environment.GetEnvironmentVariable(FlutterCommandEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim().Trim('"');
        }

        var flutterRoot = Environment.GetEnvironmentVariable("FLUTTER_ROOT");
        var flutterBin = string.IsNullOrWhiteSpace(flutterRoot) ? null : Path.Combine(flutterRoot.Trim().Trim('"'), "bin");
        return ExecutableLocator.TryResolve("flutter", out var fromPath, flutterBin) ? fromPath : "flutter";
    }

    private static string WritePresenceDefinesFile(string presenceToken)
    {
        var directory = Directory.CreateTempSubdirectory("intochat-os-presence-").FullName;
        var path = Path.Combine(directory, "presence-defines.json");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var stream = new FileStream(path, options);
        JsonSerializer.Serialize(stream, new Dictionary<string, string> { ["INTOCHAT_PRESENCE_TOKEN"] = presenceToken });
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDeleteDirectory(directory);
        return "--dart-define-from-file=" + path;
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class UiDevState(IntoChatOSBuilder brain) : IntoChatOSModuleProjection
    {
        private readonly string _presenceToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
        private IResourceBuilder<ExecutableResource>? _ui;
        private IResourceBuilder<IResourceWithEndpoints>? _front;
        private EndpointReference? _kernel;

        internal string PresenceToken => _presenceToken;
        internal bool HasUiHost => _ui is not null;

        internal void EnsureUi()
        {
            if (_ui is not null)
            {
                return;
            }

            var appHost = brain.ApplicationBuilder;
            var uiDir = ResolveUiDirectory(appHost.AppHostDirectory, appHost.Configuration["IntoChatOS:Modules:ui:Hosting:WorkingDirectory"]);
            var target = ResolveDeviceTarget(appHost.Configuration);
            var hosting = UiPackage.Descriptor.Hosting;
            var moduleName = hosting?.ResourceName ?? UiPackage.SoftwareId.Name;
            var executableName = brain.ChildName(moduleName, "client", $"{moduleName}-client");
            var command = ResolveFlutterCommand(appHost.Configuration);

            List<string> args = ["run", "-d", target, WritePresenceDefinesFile(_presenceToken)];
            if (appHost.Configuration.GetValue<bool>("IntoChatOS:Modules:ui:Hosting:ReleaseBuild"))
            {
                args.Add("--release");
            }

            var moduleNode = brain.GetOrAddModuleNode(moduleName);
            var ui = appHost.AddExecutable(executableName, command, uiDir, [.. args])
                .WithEnvironment(static context => ChildEnvironmentPolicy.ScrubObjects(context.EnvironmentVariables))
                .WithParentRelationship(moduleNode);

            if (hosting?.Environment is { } env)
            {
                foreach (var (key, value) in env)
                {
                    _ = ui.WithEnvironment(key, value);
                }
            }

            if (_front is not null)
            {
                _ = ui.WithAnnotation(new WaitAnnotation(_front.Resource, WaitType.WaitUntilHealthy, exitCode: 0));
            }

            _ui = ui;
            brain.AddProjection(this);
        }

        internal void BindFront(IResourceBuilder<IResourceWithEndpoints> front)
        {
            _front = front;
            _ui?.WithAnnotation(new WaitAnnotation(front.Resource, WaitType.WaitUntilHealthy, exitCode: 0));
        }

        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            if (_ui is null)
            {
                return;
            }

            _ = builder.WithEnvironment(PresenceProof.TokenHashEnvironmentVariable, PresenceProof.ComputeTokenHash(_presenceToken));
            if (_kernel is not null)
            {
                return;
            }

            _kernel = builder.GetEndpoint("http");
            _ = _ui
                .WithEnvironment(context => context.EnvironmentVariables[UIBaseEnvironmentVariable] = _front?.GetEndpoint("https") ?? _kernel!)
                .WithAnnotation(new WaitAnnotation(builder.Resource, WaitType.WaitUntilHealthy, exitCode: 0));
        }

        private static string ResolveDeviceTarget(IConfiguration configuration)
        {
            var configured = configuration["IntoChatOS:Modules:ui:Hosting:DeviceTarget"]
                ?? configuration["IntoChatOS:Modules:flutter:Hosting:DeviceTarget"];
            return string.IsNullOrWhiteSpace(configured) || string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase)
                ? CurrentHostDeviceTarget
                : configured.Trim();
        }
    }
}
