using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Neurons;
using IntoChat.Rules;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Runtime;

internal static class OsNeuronMethodInvoker
{
    public static async Task<OsNeuronRpcReplySignal> InvokeRpcAsync(
        Neuron target,
        OsNeuronRpcInvokeSignal rpc,
        IServiceProvider? services,
        CancellationToken ct)
    {
        try
        {
            var contractType = ResolveTargetType(target.GetType(), rpc.Call.Contract);
            var shaped = RuntimeProtocol.Shape(rpc.Call.Arguments);
            var arranged = NeuronBinder.Arrange(contractType, rpc.Call.Method, shaped);
            if (services is not null)
            {
                var gate = services.GetService<AccessGate>();
                var descriptor = CallCatalog.GetOrCreate(contractType).Candidates(rpc.Call.Method)
                    .FirstOrDefault(d => d.Method == arranged.Method);
                if (gate is not null && descriptor is not null)
                {
                    await gate.Admit(rpc.Target, descriptor, ct);
                }
            }
            var args = NeuronBinder.DeserializeArguments(arranged, ct);

            var rawResult = arranged.Method.Invoke(target, args);
            return await MaterializeReplyAsync(rpc.CorrelationId, arranged.Method.ReturnType, rawResult, ct);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
        {
            return Failure(rpc.CorrelationId, inner);
        }
        catch (Exception ex)
        {
            return Failure(rpc.CorrelationId, ex);
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron reaction methods are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Neuron reaction methods are preserved by AotPreservationGenerator.")]
    public static async Task InvokeReactionsAsync(Neuron target, Signal signal, CancellationToken ct)
    {
        var signalType = signal.GetType();
        var methods = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        for (var i = 0; i < methods.Length; i++)
        {
            var method = methods[i];
            if (!method.IsDefined(typeof(OnAttribute), inherit: false)) { continue; }
            var parameters = method.GetParameters();
            if (parameters.Length is < 1 or > 2) { continue; }
            if (!parameters[0].ParameterType.IsAssignableFrom(signalType)) { continue; }

            object?[] args;
            if (parameters.Length == 1)
            {
                args = [signal];
            }
            else if (parameters[1].ParameterType == typeof(CancellationToken))
            {
                args = [signal, ct];
            }
            else
            {
                continue;
            }

            var raw = method.Invoke(target, args);
            await AwaitVoidLikeAsync(raw);
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron interfaces are preserved by AotPreservationGenerator.")]
    private static Type ResolveTargetType(Type neuronType, string contractName)
    {
        if (string.IsNullOrWhiteSpace(contractName)) { return neuronType; }
        foreach (var iface in neuronType.GetInterfaces())
        {
            if (string.Equals(iface.FullName, contractName, StringComparison.Ordinal)
                || string.Equals(iface.Name, contractName, StringComparison.Ordinal)
                || string.Equals(NeuronAliases.Of(iface), contractName, StringComparison.Ordinal))
            {
                return iface;
            }
        }

        return neuronType;
    }

    private static async Task<OsNeuronRpcReplySignal> MaterializeReplyAsync(
        string correlationId,
        Type declaredReturnType,
        object? rawResult,
        CancellationToken ct)
    {
        if (declaredReturnType == typeof(void) || rawResult is null)
        {
            return Success(correlationId, null, null);
        }

        if (rawResult is Task task)
        {
            await task;
            if (!declaredReturnType.IsGenericType)
            {
                return Success(correlationId, null, null);
            }

            var value = ReadTaskResult(task);
            var valueType = declaredReturnType.GetGenericArguments()[0];
            return Success(correlationId, EncodeValue(value, valueType), null);
        }

        if (rawResult is ValueTask valueTask)
        {
            await valueTask;
            return Success(correlationId, null, null);
        }

        if (declaredReturnType.IsGenericType && declaredReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            var asTask = InvokeAsTask(rawResult);
            await asTask;
            var value = ReadTaskResult(asTask);
            var valueType = declaredReturnType.GetGenericArguments()[0];
            return Success(correlationId, EncodeValue(value, valueType), null);
        }

        if (declaredReturnType.IsGenericType && declaredReturnType.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
        {
            var itemType = declaredReturnType.GetGenericArguments()[0];
            var items = await CollectAsyncStreamAsync(rawResult, itemType, ct);
            return Success(correlationId, null, items);
        }

        return Success(correlationId, EncodeValue(rawResult, declaredReturnType), null);
    }

    private static async Task AwaitVoidLikeAsync(object? raw)
    {
        if (raw is null) { return; }
        if (raw is Task task)
        {
            await task;
            return;
        }

        if (raw is ValueTask vt)
        {
            await vt;
            return;
        }

        var type = raw.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            await InvokeAsTask(raw);
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Task<T>.Result is always preserved on generic Task.")]
    private static object? ReadTaskResult(Task task)
        => task.GetType().GetProperty(nameof(Task<object>.Result))?.GetValue(task);

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "ValueTask<T>.AsTask is always preserved on generic ValueTask.")]
    private static Task InvokeAsTask(object valueTask)
        => (Task)valueTask.GetType().GetMethod(nameof(ValueTask<object>.AsTask))!.Invoke(valueTask, null)!;

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "IAsyncEnumerable<T> methods are preserved on streaming contracts.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "IAsyncEnumerable<T> is instantiated by the caller contract.")]
    private static async Task<byte[][]> CollectAsyncStreamAsync(object stream, Type itemType, CancellationToken ct)
    {
        var enumerableInterface = typeof(IAsyncEnumerable<>).MakeGenericType(itemType);
        var enumeratorInterface = typeof(IAsyncEnumerator<>).MakeGenericType(itemType);
        var getEnumerator = stream.GetType().GetMethod("GetAsyncEnumerator", [typeof(CancellationToken)])
            ?? enumerableInterface.GetMethod("GetAsyncEnumerator", [typeof(CancellationToken)])!;
        var enumerator = getEnumerator.Invoke(stream, [ct])!;
        var moveNextMethod = enumeratorInterface.GetMethod(nameof(IAsyncEnumerator<object>.MoveNextAsync))!;
        var currentProp = enumeratorInterface.GetProperty(nameof(IAsyncEnumerator<object>.Current))!;
        var items = new List<byte[]>();

        try
        {
            while (await (ValueTask<bool>)moveNextMethod.Invoke(enumerator, null)!)
            {
                var item = currentProp.GetValue(enumerator);
                items.Add(EncodeValue(item, itemType));
            }
        }
        finally
        {
            if (enumerator is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync();
            }
        }

        return [.. items];
    }

    private static byte[] EncodeValue(object? value, Type type)
        => RuntimeProtocol.SerializeToUtf8Bytes(value, type);

    private static OsNeuronRpcReplySignal Success(string correlationId, byte[]? resultUtf8, byte[][]? streamItemsUtf8)
        => new(correlationId, true, resultUtf8, streamItemsUtf8, null, null);

    private static OsNeuronRpcReplySignal Failure(string correlationId, Exception ex)
    {
        var detail = ex switch
        {
            IntoChat.Units.ActivationRefusedException refused => refused.Reason,
            ConfinementDenied denied => denied.Reason.ToString(),
            RuleViolationException rule => JsonSerializer.Serialize(rule.Rejected, OsRuntimeBridgeJsonContext.Default.Rejected),
            _ => null,
        };
        return new(correlationId, false, null, null, ex.GetType().FullName ?? ex.GetType().Name, ex.Message, detail);
    }
}
