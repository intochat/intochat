using System.Reflection;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Invocation;

public static class TaskBoxing
{
    public static async Task<object?> ResultAsync(Task task, Type? resultType)
    {
        if (resultType is null) { await task.ConfigureAwait(true); return null; }
        if (ReturnTypeBoxers.TryUnwrapTask(task, resultType, out var boxed))
        {
            return await boxed.ConfigureAwait(true);
        }

        await task.ConfigureAwait(true);
        var taskType = task.GetType();
        if (AssemblyTypeRegistry.TryGetPreserved(taskType, out var preserved))
        {
            return preserved.Type.GetProperty("Result")?.GetValue(task);
        }

        throw new InvalidOperationException($"Task result type '{resultType.FullName}' is not registered in ReturnTypeBoxers.");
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
            var resultType = valueTaskType.GetGenericArguments()[0];
            if (ReturnTypeBoxers.TryUnwrapValueTask(rawResult, resultType, cancellationToken, out var boxed))
            {
                return await boxed.ConfigureAwait(false);
            }

            if (AssemblyTypeRegistry.TryGetPreserved(valueTaskType, out var preserved))
            {
                var asTask = (Task)preserved.Type.GetMethod("AsTask", BindingFlags.Instance | BindingFlags.Public)!.Invoke(rawResult, null)!;
                await asTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                return await ResultAsync(asTask, resultType).ConfigureAwait(false);
            }

            throw new InvalidOperationException($"ValueTask result type '{resultType.FullName}' is not registered in ReturnTypeBoxers.");
        }
        return rawResult;
    }
}
