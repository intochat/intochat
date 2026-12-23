using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using IntoChat.Contracts;

namespace IntoChat.Invocation;

public partial class NeuronProxy : DispatchProxy
{
    private static readonly ConcurrentDictionary<Type, string> ContractNames = new();
    private static readonly ConcurrentDictionary<Type, Func<NeuronId, IInvocationSink, object>> Factories = new();
    private static readonly ConcurrentDictionary<MethodInfo, ProxyMethod> Methods = new();

    private IInvocationSink _sink = null!;
    private string _contract = "";
    private string _key = "";

    public NeuronId Target { get; private set; }

    public static void Register<T>(Func<NeuronId, IInvocationSink, T> factory) where T : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        Factories[typeof(T)] = (id, sink) => factory(id, sink);
    }

    public static T Initialize<T>(NeuronProxy proxy, NeuronId id, IInvocationSink sink) where T : class
    {
        ArgumentNullException.ThrowIfNull(proxy);
        ArgumentNullException.ThrowIfNull(sink);
        proxy._sink = sink;
        proxy._contract = ContractName(typeof(T));
        proxy.Target = id;
        proxy._key = id.ToString();
        return (T)(object)proxy;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Native AOT uses compile-time AotPreservationGenerator proxy factories in Factories.")]
    [UnconditionalSuppressMessage("Trimming", "IL2111", Justification = "Native AOT uses compile-time AotPreservationGenerator proxy factories in Factories.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Native AOT uses compile-time AotPreservationGenerator proxy factories in Factories.")]
    public static object Create(Type contract, NeuronId id, IInvocationSink sink)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(sink);
        if (!contract.IsInterface) { throw new ArgumentException($"{contract.Name} is not an interface; neuron contracts are interfaces.", nameof(contract)); }
        if (Factories.TryGetValue(contract, out var factory)) { return factory(id, sink); }
        var generic = typeof(NeuronProxy).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == nameof(Create) && m.IsGenericMethodDefinition);
        return generic.MakeGenericMethod(contract).Invoke(null, [id, sink])!;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Native AOT uses compile-time AotPreservationGenerator proxy factories in Factories.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Native AOT uses compile-time AotPreservationGenerator proxy factories in Factories.")]
    public static T Create<T>(NeuronId id, IInvocationSink sink) where T : class
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (!typeof(T).IsInterface) { throw new ArgumentException($"{typeof(T).Name} is not an interface; neuron contracts are interfaces.", nameof(T)); }
        if (Factories.TryGetValue(typeof(T), out var factory)) { return (T)factory(id, sink); }
        var proxy = Create<T, NeuronProxy>();
        return Initialize<T>((NeuronProxy)(object)proxy, id, sink);
    }

    public static string ContractName(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return contract.IsCollectible ? ReadContractName(contract) : ContractNames.GetOrAdd(contract, static type => ReadContractName(type));
    }

    private static string ReadContractName(Type contract)
        => contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias ?? contract.FullName ?? contract.Name;

    public override bool Equals(object? obj) => obj is NeuronProxy other && Target == other.Target && _contract == other._contract;

    public override int GetHashCode() => HashCode.Combine(Target, _contract);

    public override string ToString() => $"{_contract}@{Target}";

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        if (targetMethod.DeclaringType == typeof(object))
        {
            return targetMethod.Name switch
            {
                nameof(Equals) => Equals(args?[0]),
                nameof(GetHashCode) => GetHashCode(),
                nameof(ToString) => ToString(),
                _ => throw new NotSupportedException(targetMethod.Name),
            };
        }
        var (bound, call) = Prepare(targetMethod, args);
        return bound.Dispatch(this, call, bound.Shape, bound.TokenOf(args));
    }

    public Task CallOneWay(MethodInfo method, object?[] args) => _sink.Post(Target, Prepare(method, args).Call);

    public Task CallNone(MethodInfo method, object?[] args)
    {
        var (bound, call) = Prepare(method, args);
        return InvokeNone(call, bound.Shape, bound.TokenOf(args));
    }

    public Task<TResult> CallTask<TResult>(MethodInfo method, object?[] args)
    {
        var (bound, call) = Prepare(method, args);
        return Typed<TResult>(call, bound.Shape, bound.TokenOf(args));
    }

    public ValueTask<TResult> CallValueTask<TResult>(MethodInfo method, object?[] args) => new(CallTask<TResult>(method, args));

    public IAsyncEnumerable<TItem> CallStream<TItem>(MethodInfo method, object?[] args)
    {
        var (bound, call) = Prepare(method, args);
        return Items<TItem>(call, bound.TokenOf(args));
    }

    public Task CallOneWay(string method, JsonElement[] args, bool interleaved = false)
        => _sink.Post(Target, BuildCall(method, args, interleaved));

    public Task CallNone(string method, JsonElement[] args, bool interleaved = false, int timeoutMs = 0, CancellationToken ct = default)
        => InvokeNone(BuildCall(method, args, interleaved), new CallShape(timeoutMs > 0 ? TimeSpan.FromMilliseconds(timeoutMs) : null, method), ct);

    public Task<TResult> CallTask<TResult>(string method, JsonElement[] args, bool interleaved = false, int timeoutMs = 0, CancellationToken ct = default)
        => Typed<TResult>(BuildCall(method, args, interleaved), new CallShape(timeoutMs > 0 ? TimeSpan.FromMilliseconds(timeoutMs) : null, method), ct);

    public ValueTask<TResult> CallValueTask<TResult>(string method, JsonElement[] args, bool interleaved = false, int timeoutMs = 0, CancellationToken ct = default)
        => new(CallTask<TResult>(method, args, interleaved, timeoutMs, ct));

    public IAsyncEnumerable<TItem> CallStream<TItem>(string method, JsonElement[] args, bool interleaved = false, CancellationToken ct = default)
        => Items<TItem>(BuildCall(method, args, interleaved), ct);

    private RuntimeInvocation BuildCall(string method, JsonElement[] args, bool interleaved)
        => new(string.Empty, _contract, _key, method, args)
        {
            DeclaredInterleaved = interleaved ? true : null,
        };

    private (ProxyMethod Bound, RuntimeInvocation Call) Prepare(MethodInfo method, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(method);
        var bound = Bind(method);
        var call = new RuntimeInvocation(string.Empty, _contract, _key, method.Name, bound.Encode(args))
        {
            DeclaredInterleaved = bound.IsDeclaredInterleaved ? true : null,
        };
        return (bound, call);
    }

    private static ProxyMethod Bind(MethodInfo method)
        => method.DeclaringType?.IsCollectible == true || method.ReflectedType?.IsCollectible == true
            ? new ProxyMethod(method)
            : Methods.GetOrAdd(method, static m => new ProxyMethod(m));
}
