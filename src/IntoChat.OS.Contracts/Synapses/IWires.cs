namespace IntoChat.OS.Kernel;

public interface IWires
{
    Task Ensure<TSignal>(NeuronId from) where TSignal : Signal;

    Task Ensure(NeuronId from, params Type[] signals);

    Task Remove(NeuronId from);

    Task EnsureBrainWide(params Type[] signals);

    Task EnsureBrainWide(IReadOnlyList<string> signalAliases);

    Task RemoveBrainWide();
}
