using System.Collections.Concurrent;
using System.Reflection;

namespace DigitalBrain.Invocation;

[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "MakeGenericMethod path is guarded by RuntimeFeature.IsDynamicCodeSupported.")]
[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Task<T>.Result and ValueTask<T>.AsTask on contract return types are preserved by AotPreservationGenerator.")]
[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "MakeGenericMethod path is guarded by RuntimeFeature.IsDynamicCodeSupported.")]
public static class TaskBoxing
{
    private static readonly ConcurrentDictionary<Type, Func<Task, Task<object?>>> Boxes = new();
    private static readonly ConcurrentDictionary<Type, Func<object, CancellationToken, Task<object?>>> ValueTaskBoxes = new();
    private static readonly MethodInfo BoxMethod = typeof(TaskBoxing).GetMethod(nameof(Box), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo BoxValueTaskMethod = typeof(TaskBoxing).GetMethod(nameof(BoxValueTask), BindingFlags.NonPublic | BindingFlags.Static)!;

    public static async Task<object?> ResultAsync(Task task, Type? resultType)
    {
        if (resultType is null) { await task.ConfigureAwait(true); return null; }
        if (resultType.IsCollectible || !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
        {
            await task.ConfigureAwait(true);
            return task.GetType().GetProperty("Result")!.GetValue(task);
        }

        var box = Boxes.GetOrAdd(resultType, static result => BoxMethod.MakeGenericMethod(result).CreateDelegate<Func<Task, Task<object?>>>());
        return await box(task).ConfigureAwait(true);
    }

    public static async Task<object?> UnwrapAsync(object? rawResult, Type returnType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(returnType);
        if (rawResult is Task task)
        {
            await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return returnType.IsGenericType ? await ResultAsync(task, returnType.GetGenericArguments()[0]).ConfigureAwait(false) : null;
        }
        if (rawResult is ValueTask valueTask) { await valueTask.ConfigureAwait(false); return null; }
        if (rawResult is not null && rawResult.GetType() is { IsGenericType: true } valueTaskType && valueTaskType.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            return await UnwrapGenericValueTaskAsync(rawResult, valueTaskType, cancellationToken).ConfigureAwait(false);
        }
        return rawResult;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "ValueTask<T>.AsTask on contract return types is preserved by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "ValueTask<T>.AsTask on contract return types is preserved by AotPreservationGenerator.")]
    private static async Task<object?> UnwrapGenericValueTaskAsync(object rawResult, Type valueTaskType, CancellationToken cancellationToken)
    {
        var resultType = valueTaskType.GetGenericArguments()[0];
        if (resultType.IsCollectible || !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
        {
            var asTask = (Task)valueTaskType.GetMethod("AsTask", BindingFlags.Instance | BindingFlags.Public)!.Invoke(rawResult, null)!;
            await asTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            return asTask.GetType().GetProperty("Result")?.GetValue(asTask);
        }
        var box = ValueTaskBoxes.GetOrAdd(resultType, static result => BoxValueTaskMethod.MakeGenericMethod(result).CreateDelegate<Func<object, CancellationToken, Task<object?>>>());
        return await box(rawResult, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<object?> Box<T>(Task task) => await ((Task<T>)task).ConfigureAwait(true);

    private static async Task<object?> BoxValueTask<T>(object raw, CancellationToken cancellationToken)
    {
        var task = ((ValueTask<T>)raw).AsTask();
        await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }
}
