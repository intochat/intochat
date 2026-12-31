using System.Text;

namespace IntoChat.Release.Distribution;

internal static class OsBundleLaunchers
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task EnsureRootLaunchersAndMainExecutableAsync(OsBundleLayout layout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.IsMacAppBundle)
        {
            if (File.Exists(Path.Combine(layout.MacOsExecutablesDir, "IntoChat.OS")))
            {
                OsBundleStage.PatchMacInfoPlistExecutable(Path.Combine(layout.MacContentsDir, "Info.plist"), "IntoChat.OS");
            }

            await WriteMacLaunchersAsync(layout, cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteDesktopRootShimAsync(layout, cancellationToken).ConfigureAwait(false);
        PromoteRootDesktopPayloads(layout);
    }

    public static Task StageUnitHostShimAsync(OsBundleLayout layout, CancellationToken cancellationToken)
    {
        if (layout.Platform.IsWindowsDesktop())
        {
            return WriteShimAsync(
                Path.Combine(layout.UnitHostDir, "IntoChat.UnitHost.cmd"),
                "@echo off\r\n\"%~dp0IntoChat.Sandbox.exe\" --unit-host %*\r\n",
                Encoding.ASCII,
                isWindows: true,
                cancellationToken);
        }

        CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(layout.UnitHostDir, "IntoChat.Sandbox"));
        return WriteShimAsync(
            Path.Combine(layout.UnitHostDir, "IntoChat.UnitHost"),
            "#!/bin/sh\nSCRIPT_DIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\nexec \"$SCRIPT_DIR/IntoChat.Sandbox\" --unit-host \"$@\"\n",
            Utf8NoBom,
            isWindows: false,
            cancellationToken);
    }

    private static async Task WriteMacLaunchersAsync(OsBundleLayout layout, CancellationToken ct)
    {
        Directory.CreateDirectory(layout.CliDir);
        Directory.CreateDirectory(layout.RootDir);
        const string macCliScript = """
            #!/bin/sh
            set -eu
            SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
            APP_CONTENTS="$(CDPATH= cd -- "$SCRIPT_DIR/../.." && pwd)"
            if [ "${1:-}" = "--kernel-only" ] || [ "${1:-}" = "--custody-wrap" ] || [ "${1:-}" = "--pin-receiver" ]; then
                exec "$APP_CONTENTS/Resources/runtime/os/IntoChat.Kernel" "$@"
            fi
            if [ -x "$APP_CONTENTS/MacOS/IntoChat.OS" ]; then
                exec "$APP_CONTENTS/MacOS/IntoChat.OS" "$@"
            fi
            if [ -x "$APP_CONTENTS/MacOS/IntoChat" ]; then
                exec "$APP_CONTENTS/MacOS/IntoChat" "$@"
            fi
            exec "$APP_CONTENTS/MacOS/intochat_os_flutter" "$@"
            """;
        await WriteShimAsync(Path.Combine(layout.CliDir, "intochat"), macCliScript.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n", Utf8NoBom, isWindows: false, ct).ConfigureAwait(false);

        const string rootShim = """
            #!/bin/sh
            set -eu
            SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
            exec "$SCRIPT_DIR/IntoChat OS.app/Contents/Resources/cli/intochat" "$@"
            """;
        await WriteShimAsync(Path.Combine(layout.RootDir, "intochat"), rootShim.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n", Utf8NoBom, isWindows: false, ct).ConfigureAwait(false);
    }

    private static Task WriteDesktopRootShimAsync(OsBundleLayout layout, CancellationToken ct)
        => layout.Platform.IsWindowsDesktop()
            ? WriteShimAsync(
                Path.Combine(layout.RootDir, "intochat.cmd"),
                "@echo off\r\nif exist \"%~dp0IntoChat.OS.exe\" (\r\n  \"%~dp0IntoChat.OS.exe\" %*\r\n) else if exist \"%~dp0intochat_os_flutter.exe\" (\r\n  \"%~dp0intochat_os_flutter.exe\" %*\r\n) else (\r\n  \"%~dp0IntoChat.Kernel.exe\" %*\r\n)\r\n",
                Encoding.ASCII,
                isWindows: true,
                ct)
            : WriteShimAsync(
                Path.Combine(layout.RootDir, "intochat"),
                "#!/bin/sh\nset -eu\nSCRIPT_DIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\nif [ -x \"$SCRIPT_DIR/IntoChat.OS\" ]; then\n  exec \"$SCRIPT_DIR/IntoChat.OS\" \"$@\"\nfi\nif [ -x \"$SCRIPT_DIR/intochat_os_flutter\" ] && [ \"${1:-}\" != \"--kernel-only\" ]; then\n  exec \"$SCRIPT_DIR/intochat_os_flutter\" \"$@\"\nfi\nexec \"$SCRIPT_DIR/IntoChat.Kernel\" \"$@\"\n",
                Utf8NoBom,
                isWindows: false,
                ct);

    private static void PromoteRootDesktopPayloads(OsBundleLayout layout)
    {
        if (File.Exists(Path.Combine(layout.RootDir, layout.Platform.OsLauncherExecutableName())))
        {
            return;
        }

        var shellFlutterExe = Path.Combine(layout.ShellDir, layout.Platform.FlutterExecutableName());
        if (File.Exists(shellFlutterExe))
        {
            CompanionArchiveExtractor.CopyDirectoryManaged(layout.ShellDir, layout.RootDir);
            if (!layout.Platform.IsWindowsDesktop()) { CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(layout.RootDir, layout.Platform.FlutterExecutableName())); }
        }

        var stagedKernelExe = Path.Combine(layout.KernelDir, layout.Platform.KernelExecutableName());
        var rootKernelExe = Path.Combine(layout.RootDir, layout.Platform.KernelExecutableName());
        if (File.Exists(stagedKernelExe) && !File.Exists(rootKernelExe))
        {
            CompanionArchiveExtractor.CopyDirectoryManaged(layout.KernelDir, layout.RootDir);
            if (!layout.Platform.IsWindowsDesktop()) { CompanionArchiveExtractor.SetExecutableIfPosix(rootKernelExe); }
        }
    }

    private static async Task WriteShimAsync(string path, string content, Encoding encoding, bool isWindows, CancellationToken ct)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } parent) { Directory.CreateDirectory(parent); }
        await File.WriteAllTextAsync(path, content, encoding, ct).ConfigureAwait(false);
        if (!isWindows) { CompanionArchiveExtractor.SetExecutableIfPosix(path); }
    }
}
