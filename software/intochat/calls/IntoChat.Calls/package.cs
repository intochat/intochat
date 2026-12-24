namespace IntoChat.Software.IntoChat.Calls;

[SoftwarePackage("intochat", "calls", "1.0.0")]
public sealed class CallsSoftware : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "calls"), "1.0.0")
    {
        Title = "IntoChat Calls",
        Description = "Audio/video rooms over IntoChat Cloud RTC, P2P Mesh, or optional LiveKit, emitting CallStarted, SpeechTranscribed, and CallEnded signals.",
        Category = global::IntoChat.Sdk.Wire.SoftwareCategory.App,
        Delivery = global::IntoChat.Sdk.Wire.SoftwareDeliveryKind.BuiltIn,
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
