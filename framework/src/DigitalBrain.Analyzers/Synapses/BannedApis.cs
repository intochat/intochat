using System;
using System.Linq;

namespace DigitalBrain.Analyzers.Synapses;

internal static class BannedApis
{
    public static readonly string[] Namespaces =
    [
        "System.Net",
        "System.IO",
        "System.Diagnostics.Process",
        "System.Environment",
        "System.Console",
        "System.AppContext",
        "System.Progress",
        "System.Reflection",
        "System.Runtime.Loader",
        "System.Activator",
        "System.AppDomain",
        "Microsoft.CSharp.RuntimeBinder",
        "System.Runtime.InteropServices",
        "System.Runtime.CompilerServices.Unsafe",
        "System.Security.UnverifiableCodeAttribute",
        "System.Security.SuppressUnmanagedCodeSecurityAttribute",
        "System.Threading.Thread",
        "System.Threading.ThreadPool",
        "System.Threading.ThreadPoolBoundHandle",
        "System.Threading.Timer",
        "System.Timers",
        "System.Threading.Tasks.Parallel",
        "System.Threading.Tasks.TaskFactory",
        "System.Threading.Tasks.TaskScheduler",
        "System.Linq.Expressions",
    ];

    public static readonly string[] AllowedTypes =
    [
        "System.IO.MemoryStream",
        "System.IO.Stream",
        "System.Runtime.InteropServices.InAttribute",
    ];

    public static readonly string[] AllowedMembers =
    [
        "System.Environment.NewLine",
        "System.Environment.TickCount64",
    ];

    public static readonly string[] Members =
    [
        "System.Threading.Tasks.Task.Run",
        "System.Threading.Tasks.Task.Factory",
        "System.Threading.Tasks.Task.Start",
        "System.Threading.Tasks.Task.ContinueWith",
        "System.Delegate.DynamicInvoke",
        "System.Buffers.ArrayPool.Shared",
        "System.Type.GetType*",
        "System.Type.InvokeMember",
        "System.Delegate.CreateDelegate",
        "System.Threading.Tasks.Task.ConfigureAwait",
        "System.Threading.Tasks.ValueTask.ConfigureAwait",
        "System.Threading.Tasks.Task.Yield",
        "System.Threading.CancellationToken.Register",
        "System.Threading.CancellationToken.UnsafeRegister",
        "System.Threading.CancellationTokenSource.CancelAfter",
        "System.Runtime.CompilerServices.RuntimeHelpers.Box",
        "System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject",
        "System.Type.TypeHandle",
        "System.Type.MakeGenericType",
    ];

    private static readonly string[] AllowedCalls = ["System.Type.GetTypeFromHandle"];

    public static bool IsBannedType(string type)
    {
        if (AllowedTypes.Contains(type, StringComparer.Ordinal)) { return false; }

        if (type.StartsWith("System.Reflection.", StringComparison.Ordinal) && type.EndsWith("Attribute", StringComparison.Ordinal)) { return false; }

        return Namespaces.Any(banned => string.Equals(type, banned, StringComparison.Ordinal) || type.StartsWith(banned + ".", StringComparison.Ordinal));
    }

    public static bool IsBannedReference(string type) =>
        IsBannedType(type) && !AllowedMembers.Any(allowed => allowed.StartsWith(type + ".", StringComparison.Ordinal));

    public static bool IsBannedMember(string type, string member)
    {
        var property = member.StartsWith("get_", StringComparison.Ordinal) || member.StartsWith("set_", StringComparison.Ordinal) ? member.Substring(4) : member;
        if (AllowedMembers.Contains(type + "." + property, StringComparer.Ordinal)) { return false; }
        if (IsBannedType(type)) { return true; }

        var full = type + "." + property;
        if (AllowedCalls.Contains(type + "." + member, StringComparer.Ordinal)) { return false; }
        return Members.Any(banned => banned.EndsWith("*", StringComparison.Ordinal)
            ? full.StartsWith(banned.Substring(0, banned.Length - 1), StringComparison.Ordinal)
            : string.Equals(full, banned, StringComparison.Ordinal));
    }
}
