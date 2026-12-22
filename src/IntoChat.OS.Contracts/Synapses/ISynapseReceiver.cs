using IntoChat.OS.Kernel;

namespace IntoChat.OS.Units;

public interface ISynapseReceiver
{
    Task Receive(Signal signal, CancellationToken ct);

    Task Receive(JournaledSignal journaled, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(journaled);
        return Receive(journaled.Signal, ct);
    }
}
