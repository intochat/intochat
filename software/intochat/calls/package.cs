using IntoChat.Software;

namespace IntoChat.Software.IntoChat.Calls;

[SoftwarePackage("intochat", "calls", "1.0.0")]
public sealed class CallsPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "calls"), "1.0.0")
    {
        Title = "IntoChat Calls",
        Description = "WebRTC and LiveKit rooms emitting CallStarted, CallAudioSegment, and CallEnded signals with live transcription.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["ICall"],
        Scripts = ["scripts/live-transcribe.cs"],
    };
}
