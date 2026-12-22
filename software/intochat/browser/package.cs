using IntoChat.Software;

namespace IntoChat.Software.IntoChat.Browser;

[SoftwarePackage("intochat", "browser", "1.0.0")]
public sealed class BrowserPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "browser"), "1.0.0")
    {
        Title = "IntoChat Browser",
        Description = "Isolated headless Chromium automation package for web inspection, screenshots, and form workflows.",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["IBrowserAutomation"],
    };
}
