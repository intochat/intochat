namespace IntoChat.ShellApps;

public enum ShellAppKind
{
    Marketplace = 0,
    Browser = 1,
    MediaGallery = 2,
    Calls = 3,
    Settings = 4,
}

public sealed record ShellAppDescriptor(
    string AppId,
    string Title,
    ShellAppKind Kind,
    string Capability);

public interface IShellAppRegistry
{
    IReadOnlyList<ShellAppDescriptor> GetApps();

    ShellAppDescriptor? Find(string appId);
}

public sealed class DefaultShellAppRegistry : IShellAppRegistry
{
    private static readonly ShellAppDescriptor[] BuiltInApps =
    [
        new("marketplace", "Marketplace & Workspace", ShellAppKind.Marketplace, "shell.marketplace"),
        new("browser", "Browser", ShellAppKind.Browser, "shell.browser"),
        new("gallery", "Media Gallery", ShellAppKind.MediaGallery, "shell.gallery"),
        new("calls", "Calls", ShellAppKind.Calls, "shell.calls"),
        new("settings", "Settings", ShellAppKind.Settings, "shell.settings"),
    ];

    public IReadOnlyList<ShellAppDescriptor> GetApps() => BuiltInApps;

    public ShellAppDescriptor? Find(string appId)
        => Array.Find(BuiltInApps, a => string.Equals(a.AppId, appId, StringComparison.OrdinalIgnoreCase));
}
