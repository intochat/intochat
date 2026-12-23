using DigitalBrain.Engine;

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

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var transcribe = new NeuronId(context.BrainId, "calls.transcribe", "main");
        _ = context.Neuron(brainId => new LiveTranscribeNeuron(new NeuronId(brainId, "calls.transcribe", "main")))
            .Synapse(WeightedSynapse.Pin<CallStarted>(new SynapseId("calls.started"), NeuronTarget.All, transcribe))
            .Synapse(WeightedSynapse.Pin<CallAudioSegment>(new SynapseId("calls.segment"), NeuronTarget.All, transcribe))
            .Synapse(WeightedSynapse.Pin<CallEnded>(new SynapseId("calls.ended"), NeuronTarget.All, transcribe));
    }
}
