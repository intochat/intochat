using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Contracts;

namespace IntoChat.Invocation;

public partial class NeuronProxy
{
    private static readonly MethodInfo InvokeValueMethod = typeof(NeuronProxy).GetMethod(nameof(InvokeValue), BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo InvokeValueTaskMethod = typeof(NeuronProxy).GetMethod(nameof(InvokeValueTask), BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo StreamMethod = typeof(NeuronProxy).GetMethod(nameof(StreamItems), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private sealed class ProxyMethod
    {
        private readonly Type[] _parameters;
        private readonly int _token;
        private readonly MethodInfo _method;
        private Func<NeuronProxy, RuntimeInvocation, CallShape, CancellationToken, object?>? _dispatch;

        public ProxyMethod(MethodInfo method)
        {
            _method = method;
            _parameters = [.. method.GetParameters().Select(static p => p.ParameterType)];
            _token = Array.IndexOf(_parameters, typeof(CancellationToken));
            ArgumentCount = _parameters.Count(static type => type != typeof(CancellationToken));
            Shape = new CallShape(method.GetCustomAttribute<Orleans.ResponseTimeoutAttribute>()?.Timeout, method.Name);
            IsDeclaredInterleaved = method.IsDefined(typeof(Orleans.Concurrency.ReadOnlyAttribute), false) || method.IsDefined(typeof(Orleans.Concurrency.AlwaysInterleaveAttribute), false);
        }

        public int ArgumentCount { get; }

        public bool IsDeclaredInterleaved { get; }

        public CallShape Shape { get; }

        public Func<NeuronProxy, RuntimeInvocation, CallShape, CancellationToken, object?> Dispatch
            => _dispatch ??= NeuronProxy.Dispatch(_method);

        public JsonElement[] Encode(object?[]? args)
        {
            if (ArgumentCount == 0) { return []; }
            var arguments = new JsonElement[ArgumentCount];
            for (int index = 0, argument = 0; index < _parameters.Length; index++)
            {
                if (_parameters[index] == typeof(CancellationToken)) { continue; }
                arguments[argument++] = RuntimeProtocol.SerializeToElement(args is not null && index < args.Length ? args[index] : null, _parameters[index]);
            }
            return arguments;
        }

        public CancellationToken TokenOf(object?[]? args)
            => _token >= 0 && args is not null && _token < args.Length && args[_token] is CancellationToken token ? token : CancellationToken.None;
    }

    private static Func<NeuronProxy, RuntimeInvocation, CallShape, CancellationToken, object?> Dispatch(MethodInfo method)
    {
        var returnType = method.ReturnType;
        var definition = returnType.IsGenericType ? returnType.GetGenericTypeDefinition() : null;
        if (method.GetCustomAttribute<Orleans.Concurrency.OneWayAttribute>() is not null) { return DispatchOneWay(method, returnType); }
        if (returnType == typeof(Task)) { return static (proxy, call, shape, token) => proxy.InvokeNone(call, shape, token); }
        if (returnType == typeof(ValueTask)) { return static (proxy, call, shape, token) => new ValueTask(proxy.InvokeNone(call, shape, token)); }
        if (definition == typeof(Task<>)) { return Generic(InvokeValueMethod, returnType); }
        if (definition == typeof(ValueTask<>)) { return Generic(InvokeValueTaskMethod, returnType); }
        if (definition == typeof(IAsyncEnumerable<>)) { return Generic(StreamMethod, returnType); }
        throw new NotSupportedException($"{method.DeclaringType?.Name}.{method.Name} returns {returnType.Name}; neuron calls return Task, Task<T>, ValueTask, ValueTask<T> or IAsyncEnumerable<T>.");
    }

    private static Func<NeuronProxy, RuntimeInvocation, CallShape, CancellationToken, object?> DispatchOneWay(MethodInfo method, Type returnType)
    {
        if (returnType == typeof(Task)) { return static (proxy, call, _, _) => proxy._sink.Post(proxy.Target, call); }
        if (returnType == typeof(ValueTask)) { return static (proxy, call, _, _) => new ValueTask(proxy._sink.Post(proxy.Target, call)); }
        if (returnType == typeof(void)) { return static (proxy, call, _, _) => { _ = proxy._sink.Post(proxy.Target, call); return null; }; }
        throw new NotSupportedException($"{method.DeclaringType?.Name}.{method.Name} is one-way and so returns void, Task or ValueTask.");
    }

    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Called only on DispatchProxy JIT fallback.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Called only on DispatchProxy JIT fallback.")]
    private static Func<NeuronProxy, RuntimeInvocation, CallShape, CancellationToken, object?> Generic(MethodInfo open, Type returnType)
        => open.MakeGenericMethod(returnType.GetGenericArguments()[0]).CreateDelegate<Func<NeuronProxy, RuntimeInvocation, CallShape, CancellationToken, object?>>();

    private async Task<JsonElement?> Send(RuntimeInvocation call, CallShape shape, CancellationToken cancellationToken)
    {
        if (shape.Timeout is not { } timeout) { return await _sink.Invoke(Target, call, cancellationToken).ConfigureAwait(false); }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try { return await _sink.Invoke(Target, call, timeout, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException error) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{_contract}.{shape.Method} on {Target} did not answer within {timeout}.", error);
        }
    }

    private async Task InvokeNone(RuntimeInvocation call, CallShape shape, CancellationToken cancellationToken)
        => await Send(call, shape, cancellationToken).ConfigureAwait(false);

    [SuppressMessage("Performance", "CA1859", Justification = "Bound to Func<NeuronProxy, RuntimeInvocation, CallShape, CancellationToken, object?> delegate.")]
    private object InvokeValue<TResult>(RuntimeInvocation call, CallShape shape, CancellationToken cancellationToken)
        => Typed<TResult>(call, shape, cancellationToken);

    [SuppressMessage("Performance", "CA1859", Justification = "Bound to Func<NeuronProxy, RuntimeInvocation, CallShape, CancellationToken, object?> delegate.")]
    private object InvokeValueTask<TResult>(RuntimeInvocation call, CallShape shape, CancellationToken cancellationToken)
        => new ValueTask<TResult>(Typed<TResult>(call, shape, cancellationToken));

    private async Task<TResult> Typed<TResult>(RuntimeInvocation call, CallShape shape, CancellationToken cancellationToken)
    {
        var value = await Send(call, shape, cancellationToken).ConfigureAwait(false);
        return value is { } json ? (TResult)RuntimeProtocol.Deserialize(json, typeof(TResult))! : default!;
    }

    private object StreamItems<TItem>(RuntimeInvocation call, CallShape shape, CancellationToken cancellationToken)
    {
        _ = shape;
        return Items<TItem>(call, cancellationToken);
    }

    private async IAsyncEnumerable<TItem> Items<TItem>(RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var item in _sink.Stream(Target, call, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return (TItem)RuntimeProtocol.Deserialize(item, typeof(TItem))!;
        }
    }

    private readonly record struct CallShape(TimeSpan? Timeout, string Method);
}
