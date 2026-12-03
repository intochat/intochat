using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter;

/// <summary>
/// Shared Debug-level console logger factory used by Shell components only when no DI
/// <see cref="ILogger"/> or <see cref="ILoggerFactory"/> was supplied by a caller or host.
/// </summary>
internal static class ShellConsoleLog
{
    public static ILogger For<T>() => global::Microsoft.Extensions.Logging.Abstractions.NullLogger<T>.Instance;

    public static ILogger For(Type _) => global::Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
}
