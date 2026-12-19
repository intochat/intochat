using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Execution;

public static class ConfinedProcessRunners
{
    public static IConfinedProcessRunner ForCurrentPlatform(ILoggerFactory? loggerFactory = null)
        => OperatingSystem.IsWindows()
            ? new WindowsAppContainerRunner(loggerFactory?.CreateLogger<WindowsAppContainerRunner>())
            : new PosixConfinedProcessRunner(loggerFactory?.CreateLogger<PosixConfinedProcessRunner>());
}
