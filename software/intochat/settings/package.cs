namespace IntoChat.Software.IntoChat.Settings;

[SoftwarePackage("intochat", "settings", "1.0.0")]
public sealed class SettingsPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "settings");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "IntoChat Settings",
        Description = "Native settings application for AI providers, local models, software overrides, and appearance.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidedCapabilities = ["settings@1"],
        Hosting = new SoftwareHosting(
            ResourceName: "settings",
            OptionsSection: "IntoChatOS:Modules:settings:Options"),
    };
}
