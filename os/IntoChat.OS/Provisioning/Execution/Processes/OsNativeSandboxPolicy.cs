using System.Runtime.InteropServices;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software;

namespace IntoChat.Provisioning.Execution.Processes;

public enum SandboxBackendKind
{
    None = 0,
    SandboxScript = 1,
    WindowsJobObject = 2,
    MacOsSeatbelt = 3,
    LinuxLandlockBubblewrap = 4,
    DevContainer = 5,
    HostReadOnly = 6,
}

public sealed record OsNativeSandboxPlan(
    SoftwareIsolation Isolation,
    SandboxBackendKind Backend,
    string WorkspaceRoot,
    bool AllowWorkspaceWrite,
    bool AllowNetworkEgress,
    string? ProfileOrCommandSummary,
    IReadOnlyList<string> WrapperArguments)
{
    public void EnsureWriteAllowed(string targetPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        if (!AllowWorkspaceWrite)
        {
            throw new UnauthorizedAccessException(
                $"Write to '{targetPath}' is refused under isolation tier '{Isolation}' ({Backend}).");
        }

        if (Isolation is SoftwareIsolation.OsNativeSandbox or SoftwareIsolation.SandboxScript)
        {
            var root = Path.GetFullPath(WorkspaceRoot);
            var fullTarget = Path.GetFullPath(targetPath);
            var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!fullTarget.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fullTarget, root, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException(
                    $"Write to '{targetPath}' escapes sandbox workspace root '{root}'.");
            }
        }
    }
}

public static class OsNativeSandboxPolicy
{
    public static OsNativeSandboxPlan BuildPlan(
        SoftwareIsolation isolation,
        string workspaceRoot,
        OSPlatform? targetPlatform = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        var normalizedRoot = Path.GetFullPath(workspaceRoot);

        return isolation switch
        {
            SoftwareIsolation.SandboxScript => new OsNativeSandboxPlan(
                Isolation: SoftwareIsolation.SandboxScript,
                Backend: SandboxBackendKind.SandboxScript,
                WorkspaceRoot: normalizedRoot,
                AllowWorkspaceWrite: false,
                AllowNetworkEgress: false,
                ProfileOrCommandSummary: "Out-of-process collectible .pe sandbox script runner.",
                WrapperArguments: []),

            SoftwareIsolation.OsNativeSandbox => BuildOsNativePlan(normalizedRoot, targetPlatform ?? DetectCurrentPlatform()),

            SoftwareIsolation.DevContainer => new OsNativeSandboxPlan(
                Isolation: SoftwareIsolation.DevContainer,
                Backend: SandboxBackendKind.DevContainer,
                WorkspaceRoot: normalizedRoot,
                AllowWorkspaceWrite: true,
                AllowNetworkEgress: true,
                ProfileOrCommandSummary: "OCI DevContainer workspace mount.",
                WrapperArguments: []),

            SoftwareIsolation.HostReadOnly => new OsNativeSandboxPlan(
                Isolation: SoftwareIsolation.HostReadOnly,
                Backend: SandboxBackendKind.HostReadOnly,
                WorkspaceRoot: normalizedRoot,
                AllowWorkspaceWrite: false,
                AllowNetworkEgress: false,
                ProfileOrCommandSummary: "Host read-only inspection tier (writes refused).",
                WrapperArguments: []),

            SoftwareIsolation.HostTrusted => new OsNativeSandboxPlan(
                Isolation: SoftwareIsolation.HostTrusted,
                Backend: SandboxBackendKind.None,
                WorkspaceRoot: normalizedRoot,
                AllowWorkspaceWrite: true,
                AllowNetworkEgress: true,
                ProfileOrCommandSummary: "Trusted host execution.",
                WrapperArguments: []),

            _ => throw new ArgumentOutOfRangeException(nameof(isolation), isolation, "Unsupported SoftwareIsolation tier."),
        };
    }

    private static OsNativeSandboxPlan BuildOsNativePlan(string normalizedRoot, OSPlatform platform)
    {
        if (platform == OSPlatform.Windows)
        {
            return new OsNativeSandboxPlan(
                Isolation: SoftwareIsolation.OsNativeSandbox,
                Backend: SandboxBackendKind.WindowsJobObject,
                WorkspaceRoot: normalizedRoot,
                AllowWorkspaceWrite: true,
                AllowNetworkEgress: false,
                ProfileOrCommandSummary: $"Windows Job Object + AppContainer workspace restriction ({normalizedRoot}).",
                WrapperArguments: ["--job-object", "--appcontainer", "--workspace", normalizedRoot]);
        }

        if (platform == OSPlatform.OSX)
        {
            var seatbeltProfile = $"(version 1)(deny default)(allow process-exec)(allow file-read*)(allow file-write* (subpath \"{normalizedRoot}\"))";
            return new OsNativeSandboxPlan(
                Isolation: SoftwareIsolation.OsNativeSandbox,
                Backend: SandboxBackendKind.MacOsSeatbelt,
                WorkspaceRoot: normalizedRoot,
                AllowWorkspaceWrite: true,
                AllowNetworkEgress: false,
                ProfileOrCommandSummary: seatbeltProfile,
                WrapperArguments: ["sandbox-exec", "-p", seatbeltProfile]);
        }

        return new OsNativeSandboxPlan(
            Isolation: SoftwareIsolation.OsNativeSandbox,
            Backend: SandboxBackendKind.LinuxLandlockBubblewrap,
            WorkspaceRoot: normalizedRoot,
            AllowWorkspaceWrite: true,
            AllowNetworkEgress: false,
            ProfileOrCommandSummary: $"Linux Landlock/bwrap workspace sandbox ({normalizedRoot}).",
            WrapperArguments: ["bwrap", "--ro-bind", "/", "/", "--bind", normalizedRoot, normalizedRoot, "--unshare-net", "--die-with-parent"]);
    }

    private static OSPlatform DetectCurrentPlatform()
    {
        if (OperatingSystem.IsWindows()) { return OSPlatform.Windows; }
        if (OperatingSystem.IsMacOS()) { return OSPlatform.OSX; }
        return OSPlatform.Linux;
    }
}
