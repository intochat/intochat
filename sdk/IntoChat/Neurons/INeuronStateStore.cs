namespace IntoChat.Neurons;

public interface INeuronStateStore
{
    string? Read(NeuronId id);

    void Write(NeuronId id, string json);

    void Clear(NeuronId id);
}
