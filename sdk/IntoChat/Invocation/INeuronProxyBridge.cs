namespace IntoChat.Invocation;

public interface INeuronProxyBridge
{
    T CreateProxy<T>(NeuronId id, IInvocationSink sink) where T : class;

    object CreateProxy(Type contract, NeuronId id, IInvocationSink sink);

    string ContractName(Type contract);
}

public sealed class DefaultNeuronProxyBridge : INeuronProxyBridge
{
    public static DefaultNeuronProxyBridge Instance { get; } = new();

    public T CreateProxy<T>(NeuronId id, IInvocationSink sink) where T : class
        => NeuronProxy.Create<T>(id, sink);

    public object CreateProxy(Type contract, NeuronId id, IInvocationSink sink)
        => NeuronProxy.Create(contract, id, sink);

    public string ContractName(Type contract)
        => NeuronProxy.ContractName(contract);
}
