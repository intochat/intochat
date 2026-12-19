using DigitalBrain.Modules.Options;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Modules.Flutter;

public enum FlutterHostKind { Window = 0, Web = 2, None = 3 }

public sealed record FlutterHostingOptions
{
    public FlutterHostKind Kind { get; init; } = FlutterHostKind.Window;
    public string? ResourceName { get; init; }
    public string DeviceTarget { get; init; } = "auto";
    public string ShellName { get; init; } = "desk";
    public string ChatName { get; init; } = "main";
    public string? FlutterCommand { get; init; }
    public string? WorkingDirectory { get; init; }
    public bool ReleaseBuild { get; init; }
    public bool WebContainer { get; init; }
    public AndroidDebugTransport AndroidTransport { get; init; } = AndroidDebugTransport.Wireless;
    public string? AndroidDevice { get; init; }
    public IosDebugTransport IosTransport { get; init; } = IosDebugTransport.Auto;
    public string? IosDevice { get; init; }
    public string? IosUiBase { get; init; }
}

public sealed record FlutterModuleOptions : IModuleOptions
{
    [Setting] public FlutterHostingOptions Hosting { get; set; } = new();
    [Setting(Optional = true)] public string? VmServiceUri { get; set; }
    [Setting] public ComputeOptions Compute { get; set; } = new();

    public FlutterModuleOptions RunWebApp() => WithHost(FlutterHostKind.Web);
    public FlutterModuleOptions RunDesktopApp() => WithHost(FlutterHostKind.Window);
    public FlutterModuleOptions BackendOnly() => WithHost(FlutterHostKind.None);

    public void Validate()
    {
        if (!Enum.IsDefined(Hosting.Kind)) { throw new ArgumentOutOfRangeException(nameof(Hosting), "Unknown Flutter host kind."); }
        if (!Enum.IsDefined(Hosting.AndroidTransport)) { throw new ArgumentOutOfRangeException(nameof(Hosting), "Unknown Android debug transport."); }
        if (!Enum.IsDefined(Hosting.IosTransport)) { throw new ArgumentOutOfRangeException(nameof(Hosting), "Unknown iOS debug transport."); }
        if ((Hosting.ResourceName is not null && string.IsNullOrWhiteSpace(Hosting.ResourceName)) || string.IsNullOrWhiteSpace(Hosting.ShellName) || string.IsNullOrWhiteSpace(Hosting.ChatName))
        {
            throw new ArgumentException("Flutter resource, shell and chat names must be specified.");
        }
        Compute?.Validate();
    }

    private FlutterModuleOptions WithHost(FlutterHostKind kind) { Hosting = Hosting with { Kind = kind }; return this; }
}
