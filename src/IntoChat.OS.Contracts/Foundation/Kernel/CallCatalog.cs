using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;

namespace DigitalBrain.Kernel;

internal sealed class CallCatalog
{
    private static readonly ConcurrentDictionary<Type, CallCatalog> ContractCache = new();
    private static readonly ConcurrentDictionary<Type, CallCatalog> NeuronCache = new();

    private readonly Dictionary<(string Method, int Arity), CallDescriptor[]> _byMethodAndArity;
    private readonly Dictionary<(string Contract, string Method, int Arity), CallDescriptor[]> _byContractMethodAndArity;
    private readonly List<CallDescriptor> _descriptors;

    private CallCatalog(Type targetType, IEnumerable<CallDescriptor> descriptors)
    {
        TargetType = targetType;
        _descriptors = descriptors.ToList();
        _byMethodAndArity = _descriptors.GroupBy(d => (d.MethodName, d.Arity)).ToDictionary(g => g.Key, g => g.ToArray());
        _byContractMethodAndArity = _descriptors
            .Where(d => d.Contract is not null)
            .GroupBy(d => (NeuronProxy.ContractName(d.Contract!), d.MethodName, d.Arity), StringComparerTuple.Instance)
            .ToDictionary(g => g.Key, g => g.ToArray());
    }

    public Type TargetType { get; }
    public IReadOnlyList<CallDescriptor> Descriptors => _descriptors;

    public static CallCatalog Build(Type contractType)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        return new CallCatalog(contractType, DescribeMethods(contractType, contractType));
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron classes and contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static CallCatalog BuildForNeuron(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        var descriptors = new List<CallDescriptor>();
        foreach (var contract in neuronClass.GetInterfaces())
        {
            if (contract == typeof(IDisposable) || contract == typeof(IAsyncDisposable)) { continue; }
            descriptors.AddRange(DescribeMethods(contract, neuronClass));
        }
        return new CallCatalog(neuronClass, descriptors);
    }

    public static CallCatalog GetOrCreate(Type contractType)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        return contractType.IsCollectible ? Build(contractType) : ContractCache.GetOrAdd(contractType, Build);
    }

    public static CallCatalog GetOrCreateForNeuron(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        return neuronClass.IsCollectible ? BuildForNeuron(neuronClass) : NeuronCache.GetOrAdd(neuronClass, BuildForNeuron);
    }

    public bool TryResolve(string methodName, int arity, [NotNullWhen(true)] out CallDescriptor? descriptor)
    {
        ArgumentNullException.ThrowIfNull(methodName);
        if (_byMethodAndArity.TryGetValue((methodName, arity), out var candidates) && candidates.Length > 0)
        {
            descriptor = candidates[0];
            return true;
        }
        descriptor = null;
        return false;
    }

    public bool TryResolve(string contract, string methodName, int arity, [NotNullWhen(true)] out CallDescriptor? descriptor)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(methodName);
        if (_byContractMethodAndArity.TryGetValue((contract, methodName, arity), out var candidates) && candidates.Length > 0)
        {
            descriptor = candidates[0];
            return true;
        }
        return TryResolve(methodName, arity, out descriptor);
    }

    public CallDescriptor Resolve(string methodName, int arity)
        => TryResolve(methodName, arity, out var descriptor)
            ? descriptor
            : throw new BindingException($"{TargetType.Name} has no method {methodName} taking {arity} arguments.");

    public CallDescriptor Resolve(string methodName, JsonElement[] arguments)
    {
        ArgumentNullException.ThrowIfNull(methodName);
        ArgumentNullException.ThrowIfNull(arguments);
        return Describe(NeuronBinder.Arrange(TargetType, methodName, RuntimeProtocol.Shape(arguments)).Method);
    }

    public IReadOnlyList<CallDescriptor> Candidates(string methodName)
        => [.. _descriptors.Where(d => string.Equals(d.MethodName, methodName, StringComparison.Ordinal))];

    private CallDescriptor Describe(MethodInfo method)
        => _descriptors.FirstOrDefault(descriptor => descriptor.Method == method)
            ?? throw new BindingException($"{TargetType.Name} has no callable method {method.Name}.");

    private static List<CallDescriptor> DescribeMethods(Type contract, Type hostClass)
    {
        var reentrant = hostClass.IsDefined(typeof(ReentrantAttribute), inherit: true);
        var hasInterleavesWhen = hostClass.IsDefined(typeof(InterleavesWhenAttribute), inherit: true);
        var descriptors = new List<CallDescriptor>();
        foreach (var method in EligibleMethods(contract))
        {
            descriptors.Add(BuildDescriptor(contract, hostClass, method, reentrant, hasInterleavesWhen));
        }
        return descriptors;
    }

    private static CallDescriptor BuildDescriptor(Type contract, Type hostClass, MethodInfo method, bool reentrant, bool hasInterleavesWhen)
    {
        var parameterTypes = method.GetParameters().Select(p => p.ParameterType).ToArray();
        var impl = hostClass != contract && contract.IsInterface && contract.IsAssignableFrom(hostClass)
            ? CallPolicy.FindImplementationMethod(hostClass, method) : null;
        var readOnly = CallPolicy.Marked<ReadOnlyCallAttribute>(method, impl);
        var isInterleaved = reentrant || readOnly || CallPolicy.Marked<InterleavesAttribute>(method, impl);
        var scheduling = isInterleaved ? CallScheduling.Interleaved : hasInterleavesWhen ? CallScheduling.Conditional : CallScheduling.Turn;
        var (kind, resultType, isTask, streamer) = CallInvokerCompiler.AnalyzeReturnShape(method.ReturnType);
        return new CallDescriptor(method.Name, parameterTypes.Count(t => t != typeof(CancellationToken)), method.ReturnType, CallInvokerCompiler.CompileInvoker(method))
        {
            Contract = contract,
            Method = method,
            Scheduling = scheduling,
            Access = CallPolicy.AccessOf(contract, method, impl),
            ReadOnly = readOnly,
            PersonOnly = CallPolicy.IsPersonOnly(contract, method, impl),
            ParameterTypes = parameterTypes,
            Kind = kind,
            ResultType = resultType,
            IsTask = isTask,
            Timeout = CallPolicy.TimeoutOf(method, impl),
            IsOneWay = CallPolicy.IsOneWay(method, impl),
            Streamer = streamer,
        };
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces and public methods are preserved at compile time by AotPreservationGenerator.")]
    private static IEnumerable<MethodInfo> EligibleMethods(Type contract)
    {
        IEnumerable<MethodInfo> methods = contract.IsInterface
            ? contract.GetMethods().Concat(contract.GetInterfaces().SelectMany(inherited => inherited.GetMethods()))
            : contract.GetMethods(BindingFlags.Public | BindingFlags.Instance);

        return methods.Where(method => !method.IsSpecialName && !method.IsGenericMethodDefinition && !method.IsStatic
            && method.DeclaringType != typeof(object)
            && method.DeclaringType != typeof(IDisposable)
            && method.DeclaringType != typeof(IAsyncDisposable)
            && (contract.IsInterface || !CallPolicy.IsDisposeMethod(method))
            && method.GetParameters().All(parameter => !parameter.ParameterType.IsByRef))
            .DistinctBy(m => (m.Name, string.Join(",", m.GetParameters().Select(p => p.ParameterType.FullName))));
    }

    private sealed class StringComparerTuple : IEqualityComparer<(string, string, int)>
    {
        public static readonly StringComparerTuple Instance = new();

        public bool Equals((string, string, int) x, (string, string, int) y)
            => string.Equals(x.Item1, y.Item1, StringComparison.Ordinal)
            && string.Equals(x.Item2, y.Item2, StringComparison.Ordinal)
            && x.Item3 == y.Item3;

        public int GetHashCode((string, string, int) obj)
            => HashCode.Combine(StringComparer.Ordinal.GetHashCode(obj.Item1), StringComparer.Ordinal.GetHashCode(obj.Item2), obj.Item3);
    }
}
