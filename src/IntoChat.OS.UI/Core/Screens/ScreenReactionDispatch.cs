using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using DigitalBrain.Neurons;

namespace DigitalBrain.Kernel;

internal static class DeliveryScope
{
    private static readonly AsyncLocal<Frame?> Current = new();

    private sealed record Frame(object Neuron, NeuronId Publisher);

    public static IDisposable Enter(object neuron, NeuronId publisher)
    {
        var outer = Current.Value;
        Current.Value = new Frame(neuron, publisher);
        return new Exit(outer);
    }

    public static NeuronId? PublisherFor(object neuron)
        => Current.Value is { } frame && ReferenceEquals(frame.Neuron, neuron) ? frame.Publisher : null;

    private sealed class Exit(Frame? outer) : IDisposable
    {
        public void Dispose() => Current.Value = outer;
    }
}

internal static class ReactionTable
{
    private static readonly ConcurrentDictionary<(Type Class, Type Signal), MethodInfo?> Reactions = new();

    public static MethodInfo? Find(Type neuronClass, Type signal)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        ArgumentNullException.ThrowIfNull(signal);

        return neuronClass.IsCollectible || signal.IsCollectible
            ? Lookup((neuronClass, signal))
            : Reactions.GetOrAdd((neuronClass, signal), Lookup);
    }

    public static async Task<bool> React(Neuron neuron, Signal signal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        ArgumentNullException.ThrowIfNull(signal);

        if (Find(neuron.GetType(), signal.GetType()) is not { } reaction) { return false; }
        await Invoke(reaction, neuron, signal, cancellationToken).ConfigureAwait(true);
        return true;
    }

    public static async Task Invoke(MethodInfo reaction, Neuron neuron, Signal signal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reaction);
        ArgumentNullException.ThrowIfNull(neuron);
        ArgumentNullException.ThrowIfNull(signal);

        var arguments = reaction.GetParameters().Length == 2
            ? new object?[] { signal, cancellationToken }
            : [signal];

        object? returned;
        try
        {
            returned = reaction.Invoke(neuron, arguments);
        }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }

        if (returned is Task task)
        {
            await task.ConfigureAwait(true);
        }
        else if (returned is ValueTask valueTask)
        {
            await valueTask.ConfigureAwait(true);
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Neuron classes and [On] signal reaction methods are preserved at compile time by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2080", Justification = "Neuron classes and [On] signal reaction methods are preserved at compile time by AotPreservationGenerator.")]
    private static MethodInfo? Lookup((Type Class, Type Signal) key)
    {
        var candidates = new List<MethodInfo>();
        for (var type = key.Class; type is not null && type != typeof(object); type = type.BaseType)
        {
            candidates.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.IsDefined(typeof(OnAttribute), false)
                    && method.GetParameters() is { Length: 1 or 2 } parameters
                    && parameters[0].ParameterType.IsAssignableFrom(key.Signal)
                    && (parameters.Length == 1 || parameters[1].ParameterType == typeof(CancellationToken))));
        }

        return candidates
            .OrderByDescending(method => Depth(method.GetParameters()[0].ParameterType))
            .ThenBy(method => method.Name, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static int Depth(Type type)
    {
        var depth = 0;
        for (var current = type; current is not null; current = current.BaseType) { depth++; }
        return depth;
    }
}
