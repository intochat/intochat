using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Invocation;

namespace IntoChat.Kernel;

internal sealed record CallDescriptor(
    string MethodName,
    int Arity,
    Type ReturnType,
    Func<object, object?[], Task<object?>> Invoker)
{
    public required Type Contract { get; init; }

    public required MethodInfo Method { get; init; }

    public CallScheduling Scheduling { get; init; } = CallScheduling.Turn;

    public OperationAccess Access { get; init; } = OperationAccess.Owner;

    public bool ReadOnly { get; init; }

    public bool PersonOnly { get; init; }

    public Type[] ParameterTypes { get; init; } = [];

    public InvocationResultKind Kind { get; init; } = InvocationResultKind.None;

    public Type? ResultType { get; init; }

    public bool IsTask { get; init; }

    public TimeSpan? Timeout { get; init; }

    public bool IsOneWay { get; init; }

    public Func<object, CancellationToken, IAsyncEnumerable<object?>>? Streamer { get; init; }

    public Task<JsonElement?> InvokeAsync(object target, JsonElement[] arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        return InvokeCoreAsync(target, RuntimeProtocol.Shape(arguments), cancellationToken);
    }

    public IAsyncEnumerable<JsonElement> StreamAsync(object target, JsonElement[] arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        return StreamCoreAsync(target, RuntimeProtocol.Shape(arguments), cancellationToken);
    }

    private async Task<JsonElement?> InvokeCoreAsync(object target, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (Kind == InvocationResultKind.Stream)
        {
            throw new BindingException($"{Contract.Name}.{MethodName} returns a stream; stream it.");
        }

        var values = NeuronBinder.DeserializeArguments(NeuronBinder.Resolve(Method, arguments), cancellationToken);
        var returned = await Invoker(target, values).ConfigureAwait(true);
        return ResultType is null ? null : RuntimeProtocol.SerializeToElement(returned, ResultType);
    }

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
            yield return RuntimeProtocol.SerializeToElement(item, encodeAsDeclaredType ? itemType : (item?.GetType() ?? itemType));
        }
    }
}
