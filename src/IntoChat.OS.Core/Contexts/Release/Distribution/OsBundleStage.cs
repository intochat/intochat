using System.Text;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Release.Distribution;

public static class OsBundleStage
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string[] CompanionRuntimeBinaryNames = ["pin-vault", "pin-vault-gui", "ci-runners", "wg-socks"];

    public static string[] AssertInputs(string repoRoot, ClientPlatform platform, bool skipFlutter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var inputs = new List<string>();
        var uiDir = Path.Combine(repoRoot, "ui");

        if (platform.IsDesktop())
        {
            inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj"));
            inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Sandbox", "IntoChat.OS.Sandbox.csproj"));

            if (platform.IsWindowsDesktop())
            {
                inputs.Add(Path.Combine(repoRoot, "eng", "release", "winget", "IntoChat.OS.yaml"));
            }
            else if (platform.IsMacOsDesktop())
            {
                var brew = Path.Combine(repoRoot, "eng", "release", "homebrew", "intochat.rb");
                if (File.Exists(brew)) { inputs.Add(brew); }
            }

            if (!skipFlutter)
            {
                inputs.Add(Path.Combine(uiDir, "pubspec.yaml"));
                if (platform.IsWindowsDesktop())
                {
                    inputs.Add(Path.Combine(uiDir, "windows", "CMakeLists.txt"));
                }
                else if (platform.IsLinuxDesktop())
                {
                    inputs.Add(Path.Combine(uiDir, "linux", "CMakeLists.txt"));
                }
                else if (platform.IsMacOsDesktop())
                {
                    inputs.Add(Path.Combine(uiDir, "macos", "Runner.xcodeproj", "project.pbxproj"));
                }
            }
        }
        else if (platform == ClientPlatform.Android)
        {
            inputs.Add(Path.Combine(uiDir, "pubspec.yaml"));
            inputs.Add(Path.Combine(uiDir, "android", "app", "build.gradle.kts"));
        }
        else if (platform == ClientPlatform.Ios)
        {
            inputs.Add(Path.Combine(uiDir, "pubspec.yaml"));
            inputs.Add(Path.Combine(uiDir, "ios", "Runner.xcodeproj", "project.pbxproj"));
        }
        else if (platform.IsSovereignOs())
        {
            inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj"));
            inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Sandbox", "IntoChat.OS.Sandbox.csproj"));
            if (!skipFlutter)
            {
                inputs.Add(Path.Combine(uiDir, "pubspec.yaml"));
                inputs.Add(Path.Combine(uiDir, "drm", "CMakeLists.txt"));
            }
        }

        var missing = inputs.Where(static path => !File.Exists(path)).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException($"Required packaging inputs not found: {string.Join(", ", missing)}");
        }

        return [.. inputs];
    }

    public static async Task<OsBundleLayout> StageAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Platform.IsDesktop())
        {
            throw new InvalidOperationException($"'{options.Platform.ToToken()}' is a mobile Flutter client and does not stage a desktop OS bundle.");
        }

        _ = AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter);

        var rid = options.Platform.ToToken();
        var bundleRoot = options.ResolveBundleDir();
        if (Directory.Exists(bundleRoot))
        {
            Directory.Delete(bundleRoot, recursive: true);
        }

        var layout = PrepareLayoutSkeleton(bundleRoot, options.Platform, options.RepoRoot);

        // On macOS, stage the Flutter .app bundle first so Contents/Resources/runtime/* is populated directly inside IntoChat OS.app.
        if (options.Platform.IsMacOsDesktop() && !options.SkipFlutter)
        {
            await BuildFlutterDesktopShellAsync(Path.Combine(options.RepoRoot, "ui"), layout, options.Platform, cancellationToken);
        }

        Directory.CreateDirectory(layout.KernelDir);
        Directory.CreateDirectory(layout.UnitHostDir);
        Directory.CreateDirectory(layout.RuntimeBinDir);
        Directory.CreateDirectory(layout.CliDir);

        var kernelProj = Path.Combine(options.RepoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj");
        var sandboxProj = Path.Combine(options.RepoRoot, "src", "IntoChat.OS.Sandbox", "IntoChat.OS.Sandbox.csproj");

        await PublishDotnetAsync(kernelProj, options.Configuration, rid, layout.KernelDir, options.RepoRoot, cancellationToken, "--self-contained", "-p:PublishReadyToRun=true");
        SetExecutableIfPosix(Path.Combine(layout.KernelDir, options.Platform.KernelExecutableName()));

        await PublishDotnetAsync(sandboxProj, options.Configuration, rid, layout.UnitHostDir, options.RepoRoot, cancellationToken, "--self-contained", "-p:PublishReadyToRun=true");
        await StageUnitHostShimAsync(layout, cancellationToken);

        if (!options.Platform.IsMacOsDesktop() && !options.SkipFlutter)
        {
            await BuildFlutterDesktopShellAsync(Path.Combine(options.RepoRoot, "ui"), layout, options.Platform, cancellationToken);
        }

        if (!CompanionToolchainBootstrap.AreRequiredCompanionsStaged(options.RepoRoot, rid)
            && !string.Equals(Environment.GetEnvironmentVariable(CompanionToolchainBootstrap.DisableAutoBootstrapEnvVar), "1", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Environment.GetEnvironmentVariable(CompanionToolchainBootstrap.DisableAutoBootstrapEnvVar), "true", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                _ = await CompanionToolchainBootstrap.EnsureStagedForRidAsync(options.RepoRoot, rid, Console.Out, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                await Console.Out.WriteLineAsync($"[stage-os] Companion download skipped ({ex.Message}); proceeding with available local runtime binaries.".AsMemory(), cancellationToken);
            }
        }

        StageCompanionRuntimeBinariesIfPresent(options.RepoRoot, rid, layout);
        await EnsureRootLaunchersAndMainExecutableAsync(layout, cancellationToken);

        return layout;
    }

    /// <summary>
    /// Creates the deterministic directory structure for <paramref name="platform"/> under <paramref name="bundleRoot"/>.
    /// Exposed for fast unit-test verification of macOS <c>.app</c> and Windows/Linux Velopack root executable layouts.
    /// </summary>
    public static OsBundleLayout PrepareLayoutSkeleton(string bundleRoot, ClientPlatform platform, string? repoRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundleRoot);
        if (!platform.IsDesktop())
        {
            throw new ArgumentException($"Platform '{platform}' is not a desktop bundle target.", nameof(platform));
        }

        var layout = new OsBundleLayout(bundleRoot, platform);
        Directory.CreateDirectory(layout.RootDir);

        if (layout.IsMacAppBundle)
        {
            Directory.CreateDirectory(layout.MacOsExecutablesDir);
            Directory.CreateDirectory(Path.Combine(layout.MacContentsDir, "Frameworks"));
            Directory.CreateDirectory(layout.MacResourcesDir);

            if (!string.IsNullOrWhiteSpace(repoRoot))
            {
                var infoPlist = Path.Combine(repoRoot, "ui", "macos", "Runner", "Info.plist");
                var targetPlist = Path.Combine(layout.MacContentsDir, "Info.plist");
                if (File.Exists(infoPlist) && !File.Exists(targetPlist))
                {
                    File.Copy(infoPlist, targetPlist, overwrite: true);
                }
            }
        }
        else
        {
            Directory.CreateDirectory(layout.ShellDir);
        }

        Directory.CreateDirectory(layout.KernelDir);
        Directory.CreateDirectory(layout.UnitHostDir);
        Directory.CreateDirectory(layout.RuntimeBinDir);
        Directory.CreateDirectory(layout.CliDir);
        return layout;
    }

    public static async Task EnsureRootLaunchersAndMainExecutableAsync(OsBundleLayout layout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (layout.IsMacAppBundle)
        {
            Directory.CreateDirectory(layout.CliDir);
            Directory.CreateDirectory(layout.RootDir);

            const string macCliScript = """
                #!/bin/sh
                set -eu
                SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
                APP_CONTENTS="$(CDPATH= cd -- "$SCRIPT_DIR/../.." && pwd)"
                if [ "${1:-}" = "--kernel-only" ] || [ "${1:-}" = "--custody-wrap" ] || [ "${1:-}" = "--pin-receiver" ]; then
                    exec "$APP_CONTENTS/Resources/runtime/os/IntoChat.OS.Kernel" "$@"
                fi
                exec "$APP_CONTENTS/MacOS/intochat_os_flutter" "$@"
                """;
            await WriteShimAsync(Path.Combine(layout.CliDir, "intochat"), macCliScript.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n", Utf8NoBom, isWindows: false, cancellationToken);

            const string rootShim = """
                #!/bin/sh
                set -eu
                SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
                exec "$SCRIPT_DIR/IntoChat OS.app/Contents/Resources/cli/intochat" "$@"
                """;
            await WriteShimAsync(Path.Combine(layout.RootDir, "intochat"), rootShim.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n", Utf8NoBom, isWindows: false, cancellationToken);
            return;
        }

        if (layout.Platform.IsWindowsDesktop())
        {
            await WriteShimAsync(
                Path.Combine(layout.RootDir, "intochat.cmd"),
                "@echo off\r\nif exist \"%~dp0intochat_os_flutter.exe\" (\r\n  \"%~dp0intochat_os_flutter.exe\" %*\r\n) else (\r\n  \"%~dp0IntoChat.OS.Kernel.exe\" %*\r\n)\r\n",
                Encoding.ASCII,
                isWindows: true,
                cancellationToken);
        }
        else
        {
            await WriteShimAsync(
                Path.Combine(layout.RootDir, "intochat"),
                "#!/bin/sh\nset -eu\nSCRIPT_DIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\nif [ -x \"$SCRIPT_DIR/intochat_os_flutter\" ] && [ \"${1:-}\" != \"--kernel-only\" ]; then\n  exec \"$SCRIPT_DIR/intochat_os_flutter\" \"$@\"\nfi\nexec \"$SCRIPT_DIR/IntoChat.OS.Kernel\" \"$@\"\n",
                Utf8NoBom,
                isWindows: false,
                cancellationToken);
        }

        // Ensure Velopack --mainExe resolves to a real root executable inside layout.VelopackPackDir.
        // If Flutter shell was built into shell/, promote its root runtime payload so intochat_os_flutter[.exe]
        // (and on --skip-flutter builds, IntoChat.OS.Kernel[.exe]) exists directly in RootDir.
        var shellFlutterExe = Path.Combine(layout.ShellDir, layout.Platform.FlutterExecutableName());
        if (File.Exists(shellFlutterExe))
        {
            CopyDirectoryManaged(layout.ShellDir, layout.RootDir);
            if (!layout.Platform.IsWindowsDesktop())
            {
                SetExecutableIfPosix(Path.Combine(layout.RootDir, layout.Platform.FlutterExecutableName()));
            }
        }

        var stagedKernelExe = Path.Combine(layout.KernelDir, layout.Platform.KernelExecutableName());
        var rootKernelExe = Path.Combine(layout.RootDir, layout.Platform.KernelExecutableName());
        if (File.Exists(stagedKernelExe) && !File.Exists(rootKernelExe))
        {
            CopyDirectoryManaged(layout.KernelDir, layout.RootDir);
            if (!layout.Platform.IsWindowsDesktop())
            {
                SetExecutableIfPosix(rootKernelExe);
            }
        }
    }

    public static void StageCompanionRuntimeBinariesIfPresent(string repoRoot, string rid, OsBundleLayout layout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(rid);
        ArgumentNullException.ThrowIfNull(layout);

        Directory.CreateDirectory(layout.RuntimeBinDir);
        var isWindows = layout.Platform.IsWindowsDesktop();
        string[] candidateDirs =
        [
            Path.Combine(repoRoot, "artifacts", "runtime-bin", rid),
            Path.Combine(repoRoot, "eng", "runtime", rid, "bin"),
            Path.Combine(repoRoot, "tools", "bin", rid),
        ];

        foreach (var baseName in CompanionRuntimeBinaryNames)
        {
            StageSingleCompanionBinaryIfPresent(baseName, isWindows, candidateDirs, layout.RuntimeBinDir);
        }

        foreach (var dir in candidateDirs)
        {
            var devContainersSrc = Path.Combine(dir, "devcontainers");
            if (Directory.Exists(devContainersSrc))
            {
                CopyDirectoryManaged(devContainersSrc, Path.Combine(layout.RuntimeBinDir, "devcontainers"));
                break;
            }
        }
    }

    private static void StageSingleCompanionBinaryIfPresent(
        string baseName,
        bool isWindows,
        ReadOnlySpan<string> candidateDirs,
        string runtimeBinDir)
    {
        string[] fileNames = isWindows ? [$"{baseName}.exe", $"{baseName}.cmd"] : [baseName];
        foreach (var fileName in fileNames)
        {
            foreach (var dir in candidateDirs)
            {
                var source = Path.Combine(dir, fileName);
                if (!File.Exists(source))
                {
                    continue;
                }

                var dest = Path.Combine(runtimeBinDir, fileName);
                File.Copy(source, dest, overwrite: true);
                if (!isWindows)
                {
                    SetExecutableIfPosix(dest);
                }

                return;
            }
        }
    }

    private static async Task StageUnitHostShimAsync(OsBundleLayout layout, CancellationToken cancellationToken)
    {
        if (layout.Platform.IsWindowsDesktop())
        {
            await WriteShimAsync(
                Path.Combine(layout.UnitHostDir, "IntoChat.OS.UnitHost.cmd"),
                "@echo off\r\n\"%~dp0IntoChat.OS.Sandbox.exe\" --unit-host %*\r\n",
                Encoding.ASCII,
                isWindows: true,
                cancellationToken);
        }
        else
        {
            SetExecutableIfPosix(Path.Combine(layout.UnitHostDir, "IntoChat.OS.Sandbox"));
            await WriteShimAsync(
                Path.Combine(layout.UnitHostDir, "IntoChat.OS.UnitHost"),
                "#!/bin/sh\nSCRIPT_DIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\nexec \"$SCRIPT_DIR/IntoChat.OS.Sandbox\" --unit-host \"$@\"\n",
                Utf8NoBom,
                isWindows: false,
                cancellationToken);
        }
    }

    private static Task PublishDotnetAsync(string project, string configuration, string rid, string outputDir, string repoRoot, CancellationToken ct, params ReadOnlySpan<string> extraArgs)
        => RunCheckedAsync("dotnet", ["publish", project, "-c", configuration, "-r", rid, "-o", outputDir, "-p:CodeGraphRefresh=false", "-p:DebugType=none", "--nologo", .. extraArgs], repoRoot, ct);

    private static async Task WriteShimAsync(string path, string content, Encoding encoding, bool isWindows, CancellationToken ct)
    {
        var parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }

        await File.WriteAllTextAsync(path, content, encoding, ct);
        if (!isWindows) { SetExecutableIfPosix(path); }
    }

    private static async Task BuildFlutterDesktopShellAsync(string uiDir, OsBundleLayout layout, ClientPlatform platform, CancellationToken cancellationToken)
    {
        var toolchain = new FlutterToolchain(uiDir);
        if (platform.IsWindowsDesktop())
        {
            var outDir = await toolchain.BuildWindowsDesktopAsync(release: true, cancellationToken);
            CopyDirectoryPreservingLinks(outDir, layout.ShellDir);
        }
        else if (platform.IsLinuxDesktop())
        {
            var outDir = await toolchain.BuildLinuxDesktopAsync(release: true, cancellationToken);
            CopyDirectoryPreservingLinks(outDir, layout.ShellDir);
            SetExecutableIfPosix(Path.Combine(layout.ShellDir, ClientPlatformTargets.FlutterDesktopBinaryBaseName));
        }
        else if (platform.IsMacOsDesktop())
        {
            var appBundle = await toolchain.BuildMacOsDesktopAsync(release: true, cancellationToken);
            CopyDirectoryPreservingLinks(appBundle, layout.MacAppBundleDir);
            SetExecutableIfPosix(Path.Combine(layout.MacOsExecutablesDir, ClientPlatformTargets.FlutterDesktopBinaryBaseName));
        }
    }

    internal static void CopyDirectoryPreservingLinks(string sourceDir, string targetDir)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(targetDir);
            var cp = HostProcess.Run(new HostProcessRequest("cp", ["-a", Path.Combine(sourceDir, "."), targetDir]));
            if (cp.ExitCode == 0) { return; }
        }

        CopyDirectoryManaged(sourceDir, targetDir);
    }

    private static void CopyDirectoryManaged(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var dest = Path.Combine(targetDir, Path.GetFileName(file));
            var info = new FileInfo(file);
            if (info.LinkTarget is { Length: > 0 } linkTarget)
            {
                if (File.Exists(dest)) { File.Delete(dest); }
                File.CreateSymbolicLink(dest, linkTarget);
            }
            else
            {
                File.Copy(file, dest, overwrite: true);
            }
        }

        foreach (var sub in Directory.GetDirectories(sourceDir))
        {
            var dest = Path.Combine(targetDir, Path.GetFileName(sub));
            var info = new DirectoryInfo(sub);
            if (info.LinkTarget is { Length: > 0 } linkTarget)
            {
                if (Directory.Exists(dest)) { Directory.Delete(dest, recursive: true); }
                File.CreateSymbolicLink(dest, linkTarget);
            }
            else
            {
                CopyDirectoryManaged(sub, dest);
            }
        }
    }

    internal static void SetExecutableIfPosix(string path)
    {
        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    internal static Task RunCheckedAsync(
        string fileName,
        IReadOnlyList<string> args,
        string workingDirectory,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? forwardEnv = null)
        => HostProcess.RunCheckedAsync(new HostProcessRequest(fileName, args)
        {
            WorkingDirectory = workingDirectory,
            InheritConsole = true,
            CreateNoWindow = false,
            Forward = forwardEnv ?? [],
        }, cancellationToken);
}
