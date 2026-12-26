using IntoChat.Sdk.Tools.Agents;
using System.Collections.Concurrent;

namespace IntoChat.Sdk.Tools.Agents.Tools;

public sealed record OperationSpec(
    string Name,
    string Description = "",
    Type? Input = null,
    string? ParametersJson = null,
    string? SignalAlias = null);

public sealed record AppOperationsEntry(
    string AppId,
    string Title,
    OperationSpec[] Operations);

public static class StudioMountWaiterRegistry
{
    public delegate Task<bool> WaiterDelegate(
        string brain,
        string studioId,
        TimeSpan timeout,
        TimeProvider? timeProvider = null,
        CancellationToken ct = default);

    private static WaiterDelegate? s_waiter;

    public static void Register(WaiterDelegate waiter) => s_waiter = waiter;

    public static WaiterDelegate? Current => s_waiter;
}

public static class ScreenOperationsCatalog
{
    private static readonly ConcurrentDictionary<string, AppOperationsEntry> ByAppId = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Type> ScreenTypes = new(StringComparer.Ordinal);

    public static void RegisterScreenType(Type screenType)
    {
        ArgumentNullException.ThrowIfNull(screenType);
        if (screenType.AssemblyQualifiedName is { Length: > 0 } aqn) { ScreenTypes[aqn] = screenType; }
        if (screenType.FullName is { Length: > 0 } fn)
        {
            ScreenTypes[fn] = screenType;
            if (screenType.Assembly.GetName().Name is { Length: > 0 } asm)
            {
                ScreenTypes[$"{fn}, {asm}"] = screenType;
            }
        }
    }

    public static bool IsRegisteredScreenType(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) { return false; }
        var normalized = typeName.Replace("IntoChat.OS.", "IntoChat.", StringComparison.Ordinal);
        if (ScreenTypes.ContainsKey(normalized) || ScreenTypes.ContainsKey(typeName)) { return true; }
        var comma = normalized.IndexOf(',', StringComparison.Ordinal);
        if (comma <= 0) { return false; }
        var fullName = normalized[..comma].Trim();
        var rest = normalized[(comma + 1)..];
        var nextComma = rest.IndexOf(',', StringComparison.Ordinal);
        var asmName = (nextComma >= 0 ? rest[..nextComma] : rest).Trim();
        return ScreenTypes.ContainsKey($"{fullName}, {asmName}") || ScreenTypes.ContainsKey(fullName);
    }

    public static void Register(string appId, string title, OperationSpec[] operations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentNullException.ThrowIfNull(operations);
        if (operations.Length == 0) { return; }
        ByAppId.AddOrUpdate(
            appId,
            _ => new AppOperationsEntry(appId, title ?? appId, operations),
            (_, existing) => new AppOperationsEntry(appId, string.IsNullOrWhiteSpace(title) ? existing.Title : title, Merge(existing.Operations, operations)));
    }

    public static IReadOnlyCollection<AppOperationsEntry> All => [.. ByAppId.Values];

    private static OperationSpec[] Merge(OperationSpec[] existing, OperationSpec[] additional)
    {
        var seen = new HashSet<string>(existing.Select(static o => o.Name), StringComparer.Ordinal);
        var merged = new List<OperationSpec>(existing);
        foreach (var op in additional)
        {
            if (seen.Add(op.Name)) { merged.Add(op); }
        }
        return [.. merged];
    }
}
