using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
namespace IntoChat.Sdk.Sandbox;

public interface IHeldSynapseRecorder
{
    void Record(BrainId brainId, Impulse<Signal> impulse);
}
