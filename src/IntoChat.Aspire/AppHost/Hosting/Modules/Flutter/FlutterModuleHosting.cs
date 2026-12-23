using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;
using IntoChat.Aspire.Hosting;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.Flutter.Aspire.Hosting;

public sealed class FlutterHostOptions
{
    public static readonly string SectionName =
        ModuleConfiguration.ModuleOptionsSection(new ModuleId("flutter")) + ":Hosting";

    public static readonly string WebContainerKey = SectionName + ":WebContainer";

    public static FlutterHostOptions Overlay(FlutterHostOptions options, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);
        var hosting = configuration.GetSection(SectionName);
        if (!hosting.Exists()) { return options; }

        if (hosting[nameof(ResourceName)] is { } resourceName) { options.ResourceName = resourceName; }
        if (hosting[nameof(ShellName)] is { Length: > 0 } shellName) { options.ShellName = shellName; }
        if (hosting[nameof(ChatName)] is { Length: > 0 } chatName) { options.ChatName = chatName; }
        options.FlutterCommand = hosting[nameof(FlutterCommand)] ?? options.FlutterCommand;
        options.WorkingDirectory = hosting[nameof(WorkingDirectory)] ?? options.WorkingDirectory;
        if (bool.TryParse(hosting[nameof(ReleaseBuild)], out var releaseBuild)) { options.ReleaseBuild = releaseBuild; }
        if (bool.TryParse(hosting[nameof(WebContainer)], out var webContainer)) { options.WebContainer = webContainer; }
        if (Enum.TryParse<AndroidDebugTransport>(hosting[nameof(AndroidTransport)], ignoreCase: true, out var androidTransport)) { options.AndroidTransport = androidTransport; }
        options.AndroidDevice = hosting[nameof(AndroidDevice)] ?? options.AndroidDevice;
        if (Enum.TryParse<IosDebugTransport>(hosting[nameof(IosTransport)], ignoreCase: true, out var iosTransport)) { options.IosTransport = iosTransport; }
        options.IosDevice = hosting[nameof(IosDevice)] ?? options.IosDevice;
        options.IosUiBase = hosting[nameof(IosUiBase)] ?? options.IosUiBase;
        if (hosting[nameof(DeviceTarget)] is { Length: > 0 } deviceTarget && deviceTarget != ShellNames.DefaultDeviceTarget)
        {
            options.DeviceTarget = deviceTarget;
        }
        if (hosting["Kind"] is { Length: > 0 } kind)
        {
            options.Disabled = string.Equals(kind, "none", StringComparison.OrdinalIgnoreCase);
            options.Web = string.Equals(kind, "web", StringComparison.OrdinalIgnoreCase);
        }

        return options;
    }

    public bool Disabled { get; set; }
    public bool Web { get; set; }
    public string? ResourceName { get; set; }
    public string DeviceTarget { get; set; } = ShellNames.DefaultDeviceTarget;
    public string ShellName { get; set; } = ShellNames.DefaultShellName;
    public string ChatName { get; set; } = ShellNames.DefaultChatName;
    public string? FlutterCommand { get; set; }
    public string? WorkingDirectory { get; set; }
    public bool ReleaseBuild { get; set; }
    public bool WebContainer { get; set; }
    public AndroidDebugTransport AndroidTransport { get; set; } = AndroidDebugTransport.Wireless;
    public string? AndroidDevice { get; set; }
    public IosDebugTransport IosTransport { get; set; } = IosDebugTransport.Auto;
    public string? IosDevice { get; set; }
    public string? IosUiBase { get; set; }
}

public static class ShellNames
{
    public const string ModuleId = "flutter";
    public static string DesktopResourceName => ResourceNames.Child(ModuleId, CurrentHostDeviceTarget);
    public static string WindowsResourceName => ResourceNames.Child(ModuleId, "windows");
    public static string LinuxResourceName => ResourceNames.Child(ModuleId, "linux");
    public static string MacOsResourceName => ResourceNames.Child(ModuleId, "macos");
    public static string AndroidResourceName => ResourceNames.Child(ModuleId, "android");
    public static string IosResourceName => ResourceNames.Child(ModuleId, "ios");
    public static string WebResourceName => ResourceNames.Child(ModuleId, "web");
    public const string LegacyResourceName = "FlutterShell";
    public const string UIBaseEnvironmentVariable = "INTOCHATOS_UI_BASE";
    public const string ShellEnvironmentVariable = "INTOCHATOS_SHELL";
    public const string ChatEnvironmentVariable = "INTOCHATOS_CHAT";
    public const string FlutterCommandEnvironmentVariable = "FLUTTER_COMMAND";
    public const string DefaultShellName = "desk";
    public const string DefaultChatName = "main";
    public const string DefaultDeviceTarget = "auto";
    public static string CurrentHostDeviceTarget =>
        OperatingSystem.IsMacOS() ? "macos"
        : OperatingSystem.IsLinux() ? "linux"
        : "windows";
    public const string DefaultWebDeviceTarget = "web-server";
    public const string WebPlatformDirectoryName = "web";
    public const string HttpEndpointName = "http";
    public const int FlutterDdsPort = 54721;
    public const int FlutterVmServicePort = 54722;
    public const int FlutterWebPort = 54723;
    public const string FlutterWebHostname = "127.0.0.1";
}

public sealed class FlutterModuleHosting : ModuleHosting<IntoChat.BrainHost.BrainHostModule>
{
    public override ModuleId Module { get; } = new(ShellNames.ModuleId);
    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var options = FlutterHostOptions.Overlay(new FlutterHostOptions(), brain.GetModuleConfiguration(ShellNames.ModuleId));
        if (options.Disabled) { return; }

        var module = new IntoChatOSModuleBuilder<FlutterModuleHosting>(brain);
        if (options.Web)
        {
            module.RunWebApp(target => CopyOptions(options, target));
        }
        else
        {
            module.RunDesktopApp(target => CopyOptions(options, target));
        }
    }

    private static void CopyOptions(FlutterHostOptions options, FlutterHostOptions target)
    {
        target.ResourceName = options.ResourceName;
        target.DeviceTarget = options.DeviceTarget;
        target.ShellName = options.ShellName;
        target.ChatName = options.ChatName;
        target.FlutterCommand = options.FlutterCommand;
        target.WorkingDirectory = options.WorkingDirectory;
        target.ReleaseBuild = options.ReleaseBuild;
        target.WebContainer = options.WebContainer;
        target.AndroidTransport = options.AndroidTransport;
        target.AndroidDevice = options.AndroidDevice;
        target.IosTransport = options.IosTransport;
        target.IosDevice = options.IosDevice;
        target.IosUiBase = options.IosUiBase;
    }
}
