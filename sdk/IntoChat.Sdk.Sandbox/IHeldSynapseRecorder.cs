namespace IntoChat.Kernel;

public interface IHeldSynapseRecorder
{
    void Record(BrainId brainId, Impulse<Signal> impulse);
}
