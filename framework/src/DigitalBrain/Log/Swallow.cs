using Microsoft.Extensions.Logging;

namespace DigitalBrain.Log;

/// <summary>
/// Standard <see cref="ILogger"/> extension for deliberately swallowed exceptions so they remain observable at Warning level.
/// </summary>
public static partial class Swallow
{
    public static void LogSwallowed(this ILogger logger, Exception exception, string what)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(what);
        WriteSwallowed(logger, exception, what);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: {What}")]
    private static partial void WriteSwallowed(ILogger logger, Exception exception, string what);
}
