namespace DigitalBrain.Capabilities.Storage;

public interface IStorageWriteAuthorizer
{
    IDisposable BeginApproved(BrainId brain, string requester);

    Task<T> Invoke<T>(string connection, WritePlan primitive, Func<Task<T>> send, CancellationToken ct);

    Task<bool> Consume(NeuronId storageNeuron, WritePlan primitive, CancellationToken ct);
}

public interface IStorageWriteIdentity
{
    string? Current(BrainId brain);
}
