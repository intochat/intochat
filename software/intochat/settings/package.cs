namespace IntoChat.Software.IntoChat.Settings;

[SoftwarePackage("intochat", "settings", "1.0.0")]
public sealed class SettingsPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "settings"), "1.0.0")
    {
        Title = "IntoChat Settings",
        Description = "Native settings application for AI providers, local models, software overrides, and appearance.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "settings",
            OptionsSection: "IntoChatOS:Modules:settings:Options"),
        ProvidesNeuronAliases = ["ISettings"],
    };
}
