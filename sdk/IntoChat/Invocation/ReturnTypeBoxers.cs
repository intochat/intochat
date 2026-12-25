using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace IntoChat.Invocation;

public static class ReturnTypeBoxers
{
    private static readonly ConcurrentDictionary<Type, Func<Task, Task<object?>>> TaskBoxers = new();
    private static readonly ConcurrentDictionary<Type, Func<object, CancellationToken, Task<object?>>> ValueTaskBoxers = new();
    private static readonly ConcurrentDictionary<Type, Func<object, CancellationToken, IAsyncEnumerable<object?>>> StreamBoxers = new();

    static ReturnTypeBoxers()
    {
        Register<string>();
        Register<string[]>();
        Register<bool>();
        Register<int>();
        Register<int[]>();
        Register<long>();
        Register<long[]>();
        Register<double>();
        Register<double[]>();
        Register<float>();
        Register<float[]>();
        Register<byte[]>();
        Register<object>();
    }

    public static void Register<T>()
    {
        var type = typeof(T);
        TaskBoxers.TryAdd(type, static task => BoxTaskAsync<T>(task));
        ValueTaskBoxers.TryAdd(type, static (raw, ct) => BoxValueTaskAsync<T>(raw, ct));
        StreamBoxers.TryAdd(type, static (src, ct) => BoxStreamAsync<T>(src, ct));
    }

    public static bool TryUnwrapTask(Task task, Type resultType, out Task<object?> boxed)
    {
        if (TaskBoxers.TryGetValue(resultType, out var boxer))
        {
            boxed = boxer(task);
            return true;
        }

        boxed = null!;
        return false;
    }

    public static bool TryUnwrapValueTask(object rawValueTask, Type resultType, CancellationToken ct, out Task<object?> boxed)
    {
        if (ValueTaskBoxers.TryGetValue(resultType, out var boxer))
        {
            boxed = boxer(rawValueTask, ct);
            return true;
        }

        boxed = null!;
        return false;
    }

    public static bool TryUnwrapStream(object source, Type itemType, CancellationToken ct, out IAsyncEnumerable<object?> boxed)
    {
        if (StreamBoxers.TryGetValue(itemType, out var boxer))
        {
            boxed = boxer(source, ct);
            return true;
        }

        boxed = null!;
        return false;
    }

    private static async Task<object?> BoxTaskAsync<T>(Task task)
        => await ((Task<T>)task).ConfigureAwait(false);

    private static async Task<object?> BoxValueTaskAsync<T>(object raw, CancellationToken ct)
    {
        var task = ((ValueTask<T>)raw).AsTask();
        await task.WaitAsync(ct).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }

    private static async IAsyncEnumerable<object?> BoxStreamAsync<T>(object source, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in ((IAsyncEnumerable<T>)source).WithCancellation(ct).ConfigureAwait(false))
        {
            yield return item;
        }
    }
}
