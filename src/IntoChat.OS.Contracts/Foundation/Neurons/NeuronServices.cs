using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Neurons;

public sealed record NeuronBinding(Type Service, Func<IServiceProvider, NeuronId, object> Bind);

public sealed class NeuronServices(IServiceProvider host, NeuronId neuron, IEnumerable<NeuronBinding> bindings) : IServiceProvider
{
    private readonly NeuronBinding[] _bindings = [.. bindings];
    private readonly Dictionary<Type, object> _bound = [];

    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(IServiceProvider)) { return this; }
        lock (_bound)
        {
            if (_bound.TryGetValue(serviceType, out var bound)) { return bound; }
            foreach (var binding in _bindings)
            {
                if (binding.Service == serviceType)
                {
                    return _bound[serviceType] = binding.Bind(host, neuron);
                }
            }
        }

        var resolved = host.GetService(serviceType);
        if (resolved is not null) { return resolved; }
        if (serviceType == typeof(ILoggerFactory)) { return NullLoggerFactory.Instance; }
        return serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == typeof(ILogger<>) ? ResolveLogger(serviceType) : null;
    }

    private object? ResolveLogger(Type serviceType)
    {
        var categoryType = serviceType.GetGenericArguments()[0];
        var categoryName = (categoryType.FullName ?? categoryType.Name).Replace('+', '.');
        var factory = host.GetService(typeof(ILoggerFactory)) as ILoggerFactory;
        if (factory is null)
        {
            return !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? NullLogger.Instance : GetTypedNullLogger(categoryType);
        }
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported) { return factory.CreateLogger(categoryName); }
        var logger = CreateTypedLogger(categoryType, factory);
        lock (_bound) { _bound[serviceType] = logger; }
        return logger;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported.")]
    private static object CreateTypedLogger(Type categoryType, ILoggerFactory factory)
        => Activator.CreateInstance(typeof(Logger<>).MakeGenericType(categoryType), factory)!;

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported.")]
    private static object? GetTypedNullLogger(Type categoryType)
        => typeof(NullLogger<>).MakeGenericType(categoryType)
            .GetField(nameof(NullLogger<object>.Instance))!
            .GetValue(null);
}
