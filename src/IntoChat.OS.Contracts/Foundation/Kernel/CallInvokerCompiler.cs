using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using DigitalBrain.Invocation;

namespace DigitalBrain.Kernel;

internal static class CallInvokerCompiler
{
    private static readonly MethodInfo ItemsMethod = typeof(CallInvokerCompiler).GetMethod(nameof(Items), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo CastTaskMethod = typeof(CallInvokerCompiler).GetMethod(nameof(CastTask), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo VoidTaskMethod = typeof(CallInvokerCompiler).GetMethod(nameof(VoidTask), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo CastValueTaskMethod = typeof(CallInvokerCompiler).GetMethod(nameof(CastValueTask), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo VoidValueTaskMethod = typeof(CallInvokerCompiler).GetMethod(nameof(VoidValueTask), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo FromResultMethod = typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(typeof(object));

    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses ReflectItemsAsync.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses ReflectItemsAsync.")]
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
            var streamer = RuntimeFeature.IsDynamicCodeSupported && !itemType.IsValueType
                ? ItemsMethod.MakeGenericMethod(itemType).CreateDelegate<Func<object, CancellationToken, IAsyncEnumerable<object?>>>()
                : ReflectItemsAsync;
            return (InvocationResultKind.Stream, itemType, false, streamer);
        }
        return (InvocationResultKind.Value, returnType, false, null);
    }

    internal static Func<object, object?[], Task<object?>> CompileInvoker(MethodInfo method)
    {
        var parameters = method.GetParameters();
        if (!RuntimeFeature.IsDynamicCodeSupported) { return CreateReflectionInvoker(method, parameters); }
        try { return CompileExpressionInvoker(method, parameters); }
        catch (Exception error) { _ = error; return CreateReflectionInvoker(method, parameters); }
    }

    private static Func<object, object?[], Task<object?>> CompileExpressionInvoker(MethodInfo method, ParameterInfo[] parameters)
    {
        var targetParam = Expression.Parameter(typeof(object), "target");
        var argsParam = Expression.Parameter(typeof(object?[]), "args");
        var argExpressions = BuildArgumentExpressions(argsParam, parameters);
        var callExpr = Expression.Call(Expression.Convert(targetParam, method.DeclaringType!), method, argExpressions);
        var body = BuildReturnExpression(callExpr, method.ReturnType);
        return Expression.Lambda<Func<object, object?[], Task<object?>>>(body, targetParam, argsParam).Compile();
    }

    private static Expression[] BuildArgumentExpressions(ParameterExpression argsParam, ParameterInfo[] parameters)
    {
        var result = new Expression[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var paramType = parameters[i].ParameterType;
            var arrayElem = Expression.ArrayIndex(argsParam, Expression.Constant(i));
            if (paramType == typeof(CancellationToken))
            {
                var inBounds = Expression.GreaterThan(Expression.ArrayLength(argsParam), Expression.Constant(i));
                var fallback = Expression.Constant(CancellationToken.None, typeof(CancellationToken));
                result[i] = Expression.Condition(inBounds, Expression.Convert(arrayElem, typeof(CancellationToken)), fallback);
            }
            else
            {
                result[i] = Expression.Convert(arrayElem, paramType);
            }
        }
        return result;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported.")]
    private static Expression BuildReturnExpression(MethodCallExpression callExpr, Type returnType)
    {
        if (returnType == typeof(void))
        {
            return Expression.Block(callExpr, Expression.Constant(Task.FromResult<object?>(null), typeof(Task<object?>)));
        }
        if (returnType == typeof(Task)) { return Expression.Call(VoidTaskMethod, callExpr); }
        if (returnType == typeof(ValueTask)) { return Expression.Call(VoidValueTaskMethod, callExpr); }
        var def = returnType.IsGenericType ? returnType.GetGenericTypeDefinition() : null;
        if (def == typeof(Task<>)) { return Expression.Call(CastTaskMethod.MakeGenericMethod(returnType.GetGenericArguments()[0]), callExpr); }
        if (def == typeof(ValueTask<>)) { return Expression.Call(CastValueTaskMethod.MakeGenericMethod(returnType.GetGenericArguments()[0]), callExpr); }
        return Expression.Call(FromResultMethod, Expression.Convert(callExpr, typeof(object)));
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Task<T>.Result and ValueTask<T>.AsTask on contract return types are preserved by AotPreservationGenerator.")]
    private static Func<object, object?[], Task<object?>> CreateReflectionInvoker(MethodInfo method, ParameterInfo[] parameters)
    {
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

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "IAsyncEnumerable<T> and IAsyncEnumerator<T> members are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "IAsyncEnumerable<T> and IAsyncEnumerator<T> members are preserved by AotPreservationGenerator.")]
    private static async IAsyncEnumerable<object?> ReflectItemsAsync(object source, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var getAsyncEnumerator = source.GetType().GetMethod("GetAsyncEnumerator", [typeof(CancellationToken)])
            ?? source.GetType().GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))?.GetMethod("GetAsyncEnumerator", [typeof(CancellationToken)])
            ?? throw new InvalidOperationException($"Type '{source.GetType().FullName}' does not expose GetAsyncEnumerator.");
        var enumerator = getAsyncEnumerator.Invoke(source, [cancellationToken])!;
        var enumType = enumerator.GetType();
        var moveNext = enumType.GetMethod("MoveNextAsync", Type.EmptyTypes) ?? enumType.GetInterfaces().Select(i => i.GetMethod("MoveNextAsync", Type.EmptyTypes)).FirstOrDefault(m => m is not null)!;
        var current = enumType.GetProperty("Current") ?? enumType.GetInterfaces().Select(i => i.GetProperty("Current")).FirstOrDefault(p => p is not null)!;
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

    private static async Task<object?> CastTask<T>(Task<T> task) => await task.ConfigureAwait(false);
    private static async Task<object?> VoidTask(Task task) { await task.ConfigureAwait(false); return null; }
    private static async Task<object?> CastValueTask<T>(ValueTask<T> task) => await task.ConfigureAwait(false);
    private static async Task<object?> VoidValueTask(ValueTask task) { await task.ConfigureAwait(false); return null; }

    private static async IAsyncEnumerable<object?> Items<T>(object source, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var item in ((IAsyncEnumerable<T>)source).WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }
}
