using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Invocation;

namespace DigitalBrain.Kernel;

/// <summary>
/// Strongly-typed descriptor containing method metadata and pre-compiled invocation delegate.
/// </summary>
/// <param name="MethodName">The contract method name.</param>
/// <param name="Arity">The non-token argument count.</param>
/// <param name="ReturnType">The method declared return type.</param>
/// <param name="Invoker">The pre-compiled invocation delegate executing the method in O(1) time.</param>
internal sealed record CallDescriptor(
    string MethodName,
    int Arity,
    Type ReturnType,
    Func<object, object?[], Task<object?>> Invoker)
{
    /// <summary>The interface contract declaring this method.</summary>
    public required Type Contract { get; init; }

    /// <summary>The reflected method information.</summary>
    public required MethodInfo Method { get; init; }

    /// <summary>How the call is scheduled.</summary>
    public CallScheduling Scheduling { get; init; } = CallScheduling.Turn;

    /// <summary>Access classification for caller admission.</summary>
    public OperationAccess Access { get; init; } = OperationAccess.Owner;

    /// <summary>Whether the method is read-only.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>Whether the method requires a direct person or kernel caller.</summary>
    public bool PersonOnly { get; init; }

    /// <summary>The parameter types in declaration order (including any CancellationToken).</summary>
    public Type[] ParameterTypes { get; init; } = [];

    /// <summary>Result kind (None, Value, Stream).</summary>
    public InvocationResultKind Kind { get; init; } = InvocationResultKind.None;

    /// <summary>Result type or stream item type, or null when the call returns nothing.</summary>
    public Type? ResultType { get; init; }

    /// <summary>Whether the return type is Task or ValueTask.</summary>
    public bool IsTask { get; init; }

    /// <summary>Response timeout override if declared.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Whether the call is one-way (fire and forget).</summary>
    public bool IsOneWay { get; init; }

    /// <summary>Stream item enumerator factory for IAsyncEnumerable results.</summary>
    public Func<object, CancellationToken, IAsyncEnumerable<object?>>? Streamer { get; init; }

    /// <summary>Resolves <paramref name="arguments"/> against this method and calls it on <paramref name="target"/>, returning JSON result.</summary>
    public Task<JsonElement?> InvokeAsync(object target, JsonElement[] arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        return InvokeCoreAsync(target, RuntimeProtocol.Shape(arguments), cancellationToken);
    }

    /// <summary>Calls a streaming method on <paramref name="target"/> and yields its items as JSON.</summary>
    public IAsyncEnumerable<JsonElement> StreamAsync(object target, JsonElement[] arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        return StreamCoreAsync(target, RuntimeProtocol.Shape(arguments), cancellationToken);
    }

    /// <summary>Resolves <paramref name="arguments"/> against this method and calls it on <paramref name="target"/>, returning JSON result.</summary>
    private async Task<JsonElement?> InvokeCoreAsync(object target, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (Kind == InvocationResultKind.Stream)
        {
            throw new BindingException($"{Contract.Name}.{MethodName} returns a stream; stream it.");
        }

        var values = NeuronBinder.DeserializeArguments(NeuronBinder.Resolve(Method, arguments), cancellationToken);
        var returned = await Invoker(target, values).ConfigureAwait(true);
        return ResultType is null ? null : PooledJson.Encode(returned, ResultType);
    }

    /// <summary>Calls a streaming method on <paramref name="target"/> and yields its items as JSON.</summary>
    private IAsyncEnumerable<JsonElement> StreamCoreAsync(object target, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (Kind != InvocationResultKind.Stream || Streamer is null)
        {
            throw new BindingException($"{Contract.Name}.{MethodName} does not return a stream.");
        }

        var values = NeuronBinder.DeserializeArguments(NeuronBinder.Resolve(Method, arguments), cancellationToken);
        var streamObject = Method.Invoke(target, values);
        if (streamObject is null)
        {
            throw new InvalidOperationException($"{Contract.Name}.{MethodName} returned no stream.");
        }

        return EncodeStream(Streamer(streamObject, cancellationToken), ResultType!, cancellationToken);
    }

    private static async IAsyncEnumerable<JsonElement> EncodeStream(
        IAsyncEnumerable<object?> items,
        Type itemType,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var encodeAsDeclaredType = itemType.IsDefined(typeof(System.Text.Json.Serialization.JsonPolymorphicAttribute), inherit: false)
            || (typeof(System.Runtime.CompilerServices.IUnion).IsAssignableFrom(itemType) && itemType.IsDefined(typeof(System.Runtime.CompilerServices.UnionAttribute), inherit: false));
        await foreach (var item in items.ConfigureAwait(true))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return PooledJson.Encode(item, encodeAsDeclaredType ? itemType : (item?.GetType() ?? itemType));
        }
    }
}
