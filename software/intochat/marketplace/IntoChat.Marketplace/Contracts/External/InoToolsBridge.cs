using System.Collections.Concurrent;

namespace IntoChat.Modules.AI.Agents.Tools;

internal static class ScreenOperationsCatalog
{
    private static readonly ConcurrentDictionary<string, byte> RegisteredTypes = new(StringComparer.Ordinal);

    public static void RegisterScreenType(Type? screenType)
    {
        if (screenType is null) { return; }
        if (!string.IsNullOrWhiteSpace(screenType.FullName)) { RegisteredTypes[screenType.FullName] = 0; }
        if (!string.IsNullOrWhiteSpace(screenType.AssemblyQualifiedName)) { RegisteredTypes[screenType.AssemblyQualifiedName] = 0; }
    }

    public static bool IsRegisteredScreenType(string typeName)
        => !string.IsNullOrWhiteSpace(typeName) && RegisteredTypes.ContainsKey(typeName);
}

internal static class OperationTool
{
    private static Func<string, string, TimeSpan, TimeProvider?, CancellationToken, Task<bool>>? _studioMountWaiter;

    public static void RegisterStudioMountWaiter(Func<string, string, TimeSpan, TimeProvider?, CancellationToken, Task<bool>> waiter)
        => _studioMountWaiter = waiter;

    internal static Func<string, string, TimeSpan, TimeProvider?, CancellationToken, Task<bool>>? StudioMountWaiter
        => _studioMountWaiter;
}
