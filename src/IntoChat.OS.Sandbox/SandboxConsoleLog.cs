using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Sandbox;

internal static class SandboxConsoleLog
{
    private static readonly ILoggerFactory Factory =
        LoggerFactory.Create(static builder =>
            builder.SetMinimumLevel(LogLevel.Debug)
                   .AddConsole(static options => options.LogToStandardErrorThreshold = LogLevel.Trace));

    public static ILogger<T> For<T>() => Holder<T>.Instance;

    public static ILogger For(Type type) => Factory.CreateLogger(type);

    private static class Holder<T>
    {
        public static readonly ILogger<T> Instance = Factory.CreateLogger<T>();
    }
}
