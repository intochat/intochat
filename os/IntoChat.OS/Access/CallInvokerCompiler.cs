using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Kernel;

internal static class CallInvokerCompiler
{
    internal static (InvocationResultKind Kind, Type? ResultType, bool IsTask, Func<object, CancellationToken, IAsyncEnumerable<object?>>? Streamer) AnalyzeReturnShape(Type returnType)
    {
        var definition = returnType.IsGenericType ? returnType.GetGenericTypeDefinition() : null;
        if (returnType == typeof(void) || returnType == typeof(Task) || returnType == typeof(ValueTask))
        {
            return (InvocationResultKind.None, null, returnType != typeof(void), null);
        }
        if (definition == typeof(Task<>) || definition == typeof(ValueTask<>))
        {
            return (InvocationResultKind.Value, returnType.GetGenericArguments()[0], true, null);
        }
        if (definition == typeof(IAsyncEnumerable<>))
        {
            var itemType = returnType.GetGenericArguments()[0];
            IAsyncEnumerable<object?> Streamer(object source, CancellationToken ct) =>
                ReturnTypeBoxers.TryUnwrapStream(source, itemType, ct, out var boxed)
                    ? boxed
                    : ReflectItemsAsync(source, ct);
            return (InvocationResultKind.Stream, itemType, false, Streamer);
        }
        return (InvocationResultKind.Value, returnType, false, null);
    }

    internal static Func<object, object?[], Task<object?>> CompileInvoker(MethodInfo method)
    {
        var parameters = method.GetParameters();
        return async (target, args) =>
        {
            var actualArgs = new object?[parameters.Length];
            for (var i = 0; i < parameters.Length; i++)
            {
                actualArgs[i] = parameters[i].ParameterType == typeof(CancellationToken)
                    ? (i < args.Length && args[i] is CancellationToken ct ? ct : CancellationToken.None)
                    : (i < args.Length ? args[i] : null);
            }
            object? ret;
            try { ret = method.Invoke(target, actualArgs); }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
            return await TaskBoxing.UnwrapAsync(ret, method.ReturnType, CancellationToken.None).ConfigureAwait(false);
        };
    }

    private static async IAsyncEnumerable<object?> ReflectItemsAsync(object source, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var srcType = source.GetType();
        if (!AssemblyTypeRegistry.TryGetPreserved(srcType, out var preservedSrc))
        {
            throw new InvalidOperationException($"Stream type '{srcType.FullName}' is not registered in ReturnTypeBoxers or AssemblyTypeRegistry.");
        }

        var getAsyncEnumerator = preservedSrc.Type.GetMethod("GetAsyncEnumerator", [typeof(CancellationToken)])
            ?? throw new InvalidOperationException($"Type '{srcType.FullName}' does not expose GetAsyncEnumerator.");
        var enumerator = getAsyncEnumerator.Invoke(source, [cancellationToken])!;
        var enumType = enumerator.GetType();
        if (!AssemblyTypeRegistry.TryGetPreserved(enumType, out var preservedEnum))
        {
            throw new InvalidOperationException($"Enumerator type '{enumType.FullName}' is not registered in AssemblyTypeRegistry.");
        }

        var moveNext = preservedEnum.Type.GetMethod("MoveNextAsync", Type.EmptyTypes)!;
        var current = preservedEnum.Type.GetProperty("Current")!;
        try
        {
            while (await ((ValueTask<bool>)moveNext.Invoke(enumerator, null)!).ConfigureAwait(false))
            {
                yield return current.GetValue(enumerator);
            }
        }
        finally
        {
            if (enumerator is IAsyncDisposable asyncDisposable) { await asyncDisposable.DisposeAsync().ConfigureAwait(false); }
        }
    }
}
