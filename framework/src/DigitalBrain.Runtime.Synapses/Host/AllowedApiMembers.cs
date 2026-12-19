using System.Collections.Frozen;

namespace DigitalBrain.Runtime.Synapses;

internal static class AllowedApiMembers
{
    public static readonly FrozenSet<string> RefusedMembers = FrozenSet.ToFrozenSet(
    [
        "System.Text.Json.JsonSerializerOptions.get_TypeInfoResolver*",
        "System.Text.Json.JsonSerializerOptions.set_TypeInfoResolver*",
        "System.Activator.*",
        "System.Delegate.CreateDelegate",
        "System.Delegate.DynamicInvoke",
        "System.AppDomain.*",
        "System.Environment.*",
        "System.Console.*",
        "System.GC.*",
        "System.Threading.Tasks.Task.Run",
        "System.Threading.Tasks.Task.get_Factory",
        "System.Threading.Tasks.Task.Start",
        "System.Threading.Tasks.Task.RunSynchronously",
        "System.Threading.Tasks.Task.ContinueWith",
        "System.Threading.Tasks.Task..ctor",
        "System.Threading.Tasks.ValueTask.Run",
        "System.Runtime.CompilerServices.Unsafe.*",
        "System.Runtime.InteropServices.MemoryMarshal.*",
        "System.AppContext.*",
        "System.Buffers.ArrayPool.get_Shared",
    ], StringComparer.Ordinal);

    private static readonly FrozenSet<string> RefusedMemberExact = FrozenSet.ToFrozenSet(
        RefusedMembers.Where(static m => !m.EndsWith('*')), StringComparer.Ordinal);

    private static readonly string[] RefusedMemberPrefixes =
    [
        .. RefusedMembers.Where(static m => m.EndsWith('*')).Select(static m => m[..^1]),
    ];

    private static readonly FrozenSet<string> Awaiter = FrozenSet.ToFrozenSet(
        ["GetResult", "get_IsCompleted", "OnCompleted", "UnsafeOnCompleted"], StringComparer.Ordinal);

    private static readonly FrozenSet<string> Builder = FrozenSet.ToFrozenSet(
        ["Create", "Start", "SetResult", "SetException", "SetStateMachine", "get_Task", "AwaitOnCompleted", "AwaitUnsafeOnCompleted", "MoveNext", "Complete"],
        StringComparer.Ordinal);

    public static readonly FrozenDictionary<string, FrozenSet<string>> MemberAllowList = new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
    {
        ["System.Runtime.CompilerServices.RuntimeHelpers"] = FrozenSet.ToFrozenSet(["InitializeArray", "CreateSpan", "GetSubArray", "EnsureSufficientExecutionStack"], StringComparer.Ordinal),
        ["System.Type"] = FrozenSet.ToFrozenSet(
        [
            "GetTypeFromHandle", "op_Equality", "op_Inequality", "get_Name", "get_FullName", "get_Namespace", "ToString", "Equals", "GetHashCode",
            "IsAssignableFrom", "IsAssignableTo", "get_IsValueType", "get_IsEnum", "get_IsGenericType",
        ], StringComparer.Ordinal),
        ["System.Threading.Tasks.Task"] = FrozenSet.ToFrozenSet(
        [
            "get_CompletedTask", "FromResult", "FromException", "FromCanceled", "Delay", "WhenAll", "WhenAny", "GetAwaiter", "get_IsCompleted",
            "get_IsCompletedSuccessfully", "get_IsFaulted", "get_IsCanceled", "get_Status", "get_Exception", "get_Result", "get_Id", "Dispose",
            "ToString", "Equals", "GetHashCode",
        ], StringComparer.Ordinal),
        ["System.Threading.Tasks.ValueTask"] = FrozenSet.ToFrozenSet(
        [
            ".ctor", "get_CompletedTask", "FromResult", "FromException", "FromCanceled", "AsTask", "Preserve", "GetAwaiter", "get_IsCompleted",
            "get_IsCompletedSuccessfully", "get_IsFaulted", "get_IsCanceled", "get_Result", "Equals", "GetHashCode", "op_Equality", "op_Inequality", "ToString",
        ], StringComparer.Ordinal),
        ["System.Threading.CancellationToken"] = FrozenSet.ToFrozenSet(
        [
            ".ctor", "get_None", "get_IsCancellationRequested", "get_CanBeCanceled", "ThrowIfCancellationRequested", "Equals", "GetHashCode",
            "op_Equality", "op_Inequality",
        ], StringComparer.Ordinal),
        ["System.Threading.CancellationTokenSource"] = FrozenSet.ToFrozenSet(
            [".ctor()", "Cancel()", "get_Token", "get_IsCancellationRequested", "CreateLinkedTokenSource", "Dispose", "TryReset"], StringComparer.Ordinal),
        ["System.Runtime.CompilerServices.TaskAwaiter"] = Awaiter,
        ["System.Runtime.CompilerServices.ValueTaskAwaiter"] = Awaiter,
        ["System.Runtime.CompilerServices.AsyncTaskMethodBuilder"] = Builder,
        ["System.Runtime.CompilerServices.AsyncValueTaskMethodBuilder"] = Builder,
        ["System.Runtime.CompilerServices.AsyncVoidMethodBuilder"] = Builder,
        ["System.Runtime.CompilerServices.AsyncIteratorMethodBuilder"] = Builder,
        ["System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder"] = Builder,
        ["System.Threading.Tasks.Sources.ManualResetValueTaskSourceCore"] = FrozenSet.ToFrozenSet(
        [
            "get_Version", "GetResult", "GetStatus", "Reset", "SetResult", "SetException", "OnCompleted",
            "get_RunContinuationsAsynchronously", "set_RunContinuationsAsynchronously",
        ], StringComparer.Ordinal),
        ["System.Threading.Tasks.Sources.IValueTaskSource"] = FrozenSet.ToFrozenSet(["GetResult", "GetStatus", "OnCompleted"], StringComparer.Ordinal),
        ["System.Runtime.ExceptionServices.ExceptionDispatchInfo"] = FrozenSet.ToFrozenSet(["Capture", "Throw"], StringComparer.Ordinal),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static readonly FrozenSet<string> StateMachineOnly = FrozenSet.ToFrozenSet(
    [
        "System.Runtime.CompilerServices.TaskAwaiter.OnCompleted",
        "System.Runtime.CompilerServices.TaskAwaiter.UnsafeOnCompleted",
        "System.Runtime.CompilerServices.ValueTaskAwaiter.OnCompleted",
        "System.Runtime.CompilerServices.ValueTaskAwaiter.UnsafeOnCompleted",
        "System.Runtime.CompilerServices.AsyncTaskMethodBuilder.AwaitOnCompleted",
        "System.Runtime.CompilerServices.AsyncTaskMethodBuilder.AwaitUnsafeOnCompleted",
        "System.Runtime.CompilerServices.AsyncValueTaskMethodBuilder.AwaitOnCompleted",
        "System.Runtime.CompilerServices.AsyncValueTaskMethodBuilder.AwaitUnsafeOnCompleted",
        "System.Runtime.CompilerServices.AsyncVoidMethodBuilder.AwaitOnCompleted",
        "System.Runtime.CompilerServices.AsyncVoidMethodBuilder.AwaitUnsafeOnCompleted",
        "System.Runtime.CompilerServices.AsyncIteratorMethodBuilder.AwaitOnCompleted",
        "System.Runtime.CompilerServices.AsyncIteratorMethodBuilder.AwaitUnsafeOnCompleted",
        "System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder.AwaitOnCompleted",
        "System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder.AwaitUnsafeOnCompleted",
        "System.Threading.Tasks.Sources.ManualResetValueTaskSourceCore.OnCompleted",
        "System.Threading.Tasks.Sources.IValueTaskSource.OnCompleted",
    ], StringComparer.Ordinal);

    public static readonly FrozenSet<string> ExemptMembers = FrozenSet.ToFrozenSet(
    [
        "System.Environment.get_NewLine",
        "System.Environment.get_TickCount64",
        "System.Environment.get_CurrentManagedThreadId",
        "System.Runtime.CompilerServices.Unsafe.As",
        "System.Runtime.CompilerServices.Unsafe.Add",
        "System.Runtime.InteropServices.MemoryMarshal.CreateSpan",
        "System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan",
    ], StringComparer.Ordinal);

    public static readonly FrozenSet<string> CompilerOnly = FrozenSet.ToFrozenSet(
    [
        "System.Runtime.CompilerServices.Unsafe.As",
        "System.Runtime.CompilerServices.Unsafe.Add",
        "System.Runtime.InteropServices.MemoryMarshal.CreateSpan",
        "System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan",
    ], StringComparer.Ordinal);

    public static bool IsAllowedMember(string ns, string type, string member, string parameters = "")
    {
        if (!AllowedApis.IsAllowedType(ns, type))
        {
            return false;
        }

        if (MemberAllowList.TryGetValue(type, out var members))
        {
            return members.Contains(member) || members.Contains(member + "(" + parameters + ")");
        }

        var full = type + "." + member;
        return ExemptMembers.Contains(full) || (!RefusedMemberExact.Contains(full) && !MatchesRefusedPrefix(full));
    }

    private static bool MatchesRefusedPrefix(string full)
    {
        foreach (var prefix in RefusedMemberPrefixes)
        {
            if (full.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
