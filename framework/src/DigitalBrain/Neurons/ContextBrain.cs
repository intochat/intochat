using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;

namespace DigitalBrain.Neurons;

/// <summary>Resolves <see cref="IBrain"/> contract addresses consistently across runtimes, simulation, and edge clients.</summary>
internal static class BrainAddress
{
    public static NeuronId IdOf(BrainId brain, Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        EnsureInterface(contract);
        if (PlainNeuronContracts.IsConnection(contract))
        {
            if (DefaultNeuronKeyAttribute.Of(contract) is { } defaultConnectionKey)
            {
                return IdOf(brain, contract, defaultConnectionKey);
            }
            throw new InvalidOperationException(
                $"{contract.Name} is a connection contract and requires an explicit connection key.");
        }
        if (contract == typeof(IScreen))
        {
            throw new InvalidOperationException(
                $"{contract.Name} addresses screens and requires an explicit screen key.");
        }
        var type = TypeOf(contract);
        var key = DefaultNeuronKeyAttribute.Of(contract) ?? "default";
        return NormalizeKey(brain, type, key);
    }

    public static NeuronId IdOf(BrainId brain, Type contract, string key)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        EnsureInterface(contract);

        if (PlainNeuronContracts.IsConnection(contract))
        {
            var relative = StripBrainPrefix(brain, key);
            var fullKey = $"{brain.Value}/{relative}";
            var connector = PlainNeuronContracts.ConnectorOf(fullKey)
                ?? throw new ArgumentException($"{contract.Name} addresses a connection: '{key}' is not a connection key.", nameof(key));
            return new NeuronId(brain, connector, relative);
        }

        if (contract == typeof(IScreen))
        {
            if (NeuronId.TryParse(key, out var screenId) && screenId.Brain == brain)
            {
                return screenId;
            }
            var relative = StripBrainPrefix(brain, key);
            return relative.IndexOf('/') is > 0 and var slash
                ? new NeuronId(brain, relative[..slash], relative[(slash + 1)..])
                : new NeuronId(brain, relative, "default");
        }

        var type = TypeOf(contract);
        return NormalizeKey(brain, type, key);
    }

    public static string TypeOf(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        EnsureInterface(contract);
        return DefaultNeuronTypeAttribute.Of(contract)
            ?? PlainNeuronContracts.TypeOf(contract)
            ?? contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
            ?? contract.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? throw new InvalidOperationException(
                $"{contract.Name} declares no [DefaultNeuronType] attribute and cannot be resolved without a NeuronId.");
    }

    private static NeuronId NormalizeKey(BrainId brain, string neuronType, string key)
    {
        if (NeuronId.TryParse(key, out var parsed)
            && parsed.Brain == brain
            && string.Equals(parsed.Type, neuronType, StringComparison.Ordinal))
        {
            return parsed;
        }
        return new NeuronId(brain, neuronType, StripBrainPrefix(brain, key));
    }

    private static string StripBrainPrefix(BrainId brain, string key)
    {
        var prefix = brain.Value + "/";
        return key.StartsWith(prefix, StringComparison.Ordinal) && key.Length > prefix.Length
            ? key[prefix.Length..]
            : key;
    }

    private static void EnsureInterface(Type contract)
    {
        if (!contract.IsInterface)
        {
            throw new InvalidOperationException(
                $"{contract.Name} is not an interface. IBrain.Get<T> resolves typed contract interfaces only.");
        }
    }
}

/// <summary>Streams <see cref="BrainEvent{TSignal}"/> entries from an <see cref="ISignalHistory"/> journal.</summary>
internal static class BrainSignalStream
{
    public static IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        ISignalHistory history,
        string? from,
        CancellationToken ct)
        where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(history);
        var head = history.Read(long.MaxValue, 1, ct);
        return StreamTyped<TSignal>(history, head, from, ct);
    }

    public static IAsyncEnumerable<BrainEvent<Signal>> On(
        ISignalHistory history,
        Type[] signalTypes,
        string? from,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(signalTypes);
        for (var i = 0; i < signalTypes.Length; i++)
        {
            var type = signalTypes[i] ?? throw new ArgumentException("Signal type array must not contain null.", nameof(signalTypes));
            if (!typeof(Signal).IsAssignableFrom(type))
            {
                throw new ArgumentException($"{type.Name} does not inherit from Signal.", nameof(signalTypes));
            }
        }

        if (signalTypes.Length == 0)
        {
            return Empty();
        }

        var accepted = signalTypes.ToArray();
        var head = history.Read(long.MaxValue, 1, ct);
        return StreamMulti(history, head, accepted, from, ct);
    }

    public static bool MatchesPublisher(NeuronId publisher, string? from)
    {
        if (string.IsNullOrWhiteSpace(from))
        {
            return true;
        }
        if (string.Equals(publisher.ToString(), from, StringComparison.Ordinal))
        {
            return true;
        }
        if (string.Equals(publisher.Key, from, StringComparison.Ordinal)
            || string.Equals(publisher.Type, from, StringComparison.Ordinal))
        {
            return true;
        }
        if (from.IndexOf('/') > 0)
        {
            return string.Equals($"{publisher.Brain.Value}/{publisher.Key}", from, StringComparison.Ordinal)
                || string.Equals($"{publisher.Type}/{publisher.Key}", from, StringComparison.Ordinal);
        }
        return false;
    }

    private static async IAsyncEnumerable<BrainEvent<TSignal>> StreamTyped<TSignal>(
        ISignalHistory history,
        Task<SignalPage> head,
        string? from,
        [EnumeratorCancellation] CancellationToken ct)
        where TSignal : Signal
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var since = (await head.ConfigureAwait(false)).Last;
        await foreach (var entry in history.Watch(since, linked.Token).ConfigureAwait(false))
        {
            if (entry.Signal is TSignal typed && MatchesPublisher(entry.Publisher, from))
            {
                yield return new BrainEvent<TSignal>(
                    entry.Sequence,
                    entry.Publisher,
                    entry.TraceId ?? string.Empty,
                    entry.At,
                    typed);
            }
        }
    }

    private static async IAsyncEnumerable<BrainEvent<Signal>> StreamMulti(
        ISignalHistory history,
        Task<SignalPage> head,
        Type[] accepted,
        string? from,
        [EnumeratorCancellation] CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var since = (await head.ConfigureAwait(false)).Last;
        await foreach (var entry in history.Watch(since, linked.Token).ConfigureAwait(false))
        {
            if (!MatchesPublisher(entry.Publisher, from))
            {
                continue;
            }
            var signalType = entry.Signal.GetType();
            for (var i = 0; i < accepted.Length; i++)
            {
                if (accepted[i].IsAssignableFrom(signalType))
                {
                    yield return new BrainEvent<Signal>(
                        entry.Sequence,
                        entry.Publisher,
                        entry.TraceId ?? string.Empty,
                        entry.At,
                        entry.Signal);
                    break;
                }
            }
        }
    }

    private static async IAsyncEnumerable<BrainEvent<Signal>> Empty()
    {
        await Task.CompletedTask.ConfigureAwait(false);
        yield break;
    }
}

/// <summary><see cref="IBrain"/> implementation backed by an attached <see cref="INeuronContext"/>.</summary>
internal sealed class ContextBrain(INeuronContext context) : IBrain
{
    public BrainId Id => context.Id.Brain;

    public T Get<T>() where T : class => Get<T>(BrainAddress.IdOf(Id, typeof(T)));

    public T Get<T>(string key) where T : class => Get<T>(BrainAddress.IdOf(Id, typeof(T), key));

    public T Get<T>(NeuronId id) where T : class
        => id.Brain == Id
            ? context.Get<T>(id)
            : context.Get<T>(new BindingTarget.Offered(id.Brain, id));

    public ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        return new ValueTask(context.Publish(signal));
    }

    public IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
        where TSignal : Signal
        => BrainSignalStream.On<TSignal>(RequireHistory(), from, ct);

    public IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, string? from = null, CancellationToken ct = default)
        => BrainSignalStream.On(RequireHistory(), signalTypes, from, ct);

    private ISignalHistory RequireHistory()
        => context.SignalHistory ?? throw new NotSupportedException(
            $"Context for neuron '{context.Id}' does not expose signal history streaming; react with [On] methods inside neurons or attach a signal history.");
}
