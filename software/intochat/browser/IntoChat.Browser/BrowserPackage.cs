namespace IntoChat.Browser;

[SoftwarePackage("intochat", "browser", "1.0.0")]
public sealed class BrowserPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "browser");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(BrowserPackage),
        Title = "IntoChat Browser",
        Description = "Web reading, search, and isolated browser sessions (local or IntoChat Cloud).",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "browser",
            OptionsSection: "IntoChatOS:Modules:browser:Options"),
    };
}
