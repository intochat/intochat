// os-only: the one place that picks the confined runner for the current operating system.
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Execution;

public static class ConfinedProcessRunners
{
    // Windows: Job Object, with AppContainer when a spec asks for it. Linux and macOS: bwrap or sandbox-exec.
    public static IConfinedProcessRunner ForCurrentPlatform(ILoggerFactory? loggerFactory = null)
        => OperatingSystem.IsWindows()
            ? new WindowsAppContainerRunner(loggerFactory?.CreateLogger<WindowsAppContainerRunner>())
            : new PosixConfinedProcessRunner(loggerFactory?.CreateLogger<PosixConfinedProcessRunner>());
}
