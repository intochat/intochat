namespace IntoChat.Software.IntoChat.Calls;

[SoftwarePackage("intochat", "calls", "1.0.0")]
public sealed class CallsPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "calls"), "1.0.0")
    {
        Title = "IntoChat Calls",
        Description = "WebRTC and LiveKit rooms emitting CallStarted, CallAudioSegment, and CallEnded signals with live transcription.",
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
            new SoftwareId("livekit", "livekit"),
            new SoftwareId("intochat", "chat"),
        ],
        Scripts = ["scripts/live-transcribe.cs"],
    };
}
