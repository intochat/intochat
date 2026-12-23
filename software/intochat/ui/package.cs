using IntoChat.Sdk.Wire;
using IntoChat.Software;
using IntoChat.Software.Flutter;

namespace IntoChat.Software.IntoChat.Ui;

[SoftwarePackage("intochat", "ui", "1.0.0")]
public sealed class UiPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "ui");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        Title = "IntoChat UI",
        Description = "Primary native desktop, bare-metal DRM, mobile, and WebBundle client UI for IntoChat.OS.",
        Category = SoftwareCategory.System,
        Delivery = SoftwareDeliveryKind.NativeBinary,
        Isolation = SoftwareIsolation.HostTrusted,
        BuildRequires = [FlutterToolchainSoftware.SoftwareId],
        Hosting = new SoftwareHosting(
            ResourceName: "ui",
            OptionsSection: "IntoChatOS:Modules:ui:Options",
            WebBundle: new SoftwareWebBundle(
                "https://releases.intochat.io/software/intochat/ui/1.0.0/ui-web.zip",
                StaticPathPrefix: "/"),
            Environment: new Dictionary<string, string>
            {
                ["INTOCHATOS_UI"] = "desk",
                ["INTOCHATOS_CHAT"] = "main",
            }),
    };
}
