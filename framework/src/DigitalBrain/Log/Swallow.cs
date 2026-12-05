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

    public static async Task TryAsync(Func<Task> work, ILogger logger, string what)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(what);
#pragma warning disable CA1031
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            WriteSwallowed(logger, exception, what);
        }
#pragma warning restore CA1031
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: {What}")]
    private static partial void WriteSwallowed(ILogger logger, Exception exception, string what);
}
