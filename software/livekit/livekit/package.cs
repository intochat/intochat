using IntoChat.Software;

namespace IntoChat.Software.LiveKit.LiveKit;

[SoftwarePackage("livekit", "livekit", "1.8.0")]
public sealed class LiveKitPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("livekit", "livekit"), "1.8.0")
    {
        Title = "LiveKit WebRTC SFU",
        Description = "Real-time audio/video SFU server for IntoChat Calls and Voice-to-Voice sessions.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = false,
        OciImage = "livekit/livekit-server:latest",
        Hosting = new SoftwareHosting(
            ResourceName: "livekit",
            Arguments: ["--dev", "--bind", "0.0.0.0"],
            Endpoints: [new("http", TargetPort: 7880, HostPort: 7880), new("rtc", TargetPort: 7881, HostPort: 7881)],
            ExplicitStart: true),
        ProvidesNeuronAliases = ["ILiveKit"],
    };
}
