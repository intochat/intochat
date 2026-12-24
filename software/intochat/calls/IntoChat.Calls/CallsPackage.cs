using IntoChat.Sdk.Wire;

namespace IntoChat.Calls;

[SoftwarePackage("intochat", "calls", "1.0.0")]
public sealed class CallsPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "calls");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "IntoChat Calls",
        Description = "Audio/video rooms over IntoChat Cloud RTC, P2P Mesh, or optional LiveKit, emitting CallStarted, SpeechTranscribed, and CallEnded signals.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "calls",
            ExplicitStart: true,
            OptionsSection: "IntoChatOS:Modules:media:Options"),
        Requires =
        [
            new SoftwareId("intochat", "chat"),
        ],
    };
}
