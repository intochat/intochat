using System.Text;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Aspire.Hosting.Distribution;

/// <summary>
/// Version-independent composite desktop OS bundle assembler.
/// Publishes <c>IntoChat.OS.Desktop</c> (Native AOT on Windows, SingleFile on POSIX),
/// <c>os/IntoChat.OS.Kernel</c>, <c>unithost/IntoChat.OS.Sandbox</c>, and <c>shell/</c> (Flutter desktop)
/// without any release version coupling.
/// </summary>
public static class OsBundleStage
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string[] AssertInputs(string repoRoot, ClientPlatform platform, bool skipFlutter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var inputs = new List<string>();
        var uiDir = Path.Combine(repoRoot, "ui");

        if (platform.IsDesktop())
        {
            inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Desktop", "IntoChat.OS.Desktop.csproj"));
            inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj"));
            inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Sandbox", "IntoChat.OS.Sandbox.csproj"));

            if (platform == ClientPlatform.WinX64)
            {
                inputs.Add(Path.Combine(repoRoot, "eng", "release", "winget", "IntoChat.OS.yaml"));
            }
            else if (platform == ClientPlatform.OsxArm64)
            {
                var brew = Path.Combine(repoRoot, "eng", "release", "homebrew", "intochat.rb");
                if (File.Exists(brew)) { inputs.Add(brew); }
            }

            if (!skipFlutter)
            {
                inputs.Add(Path.Combine(uiDir, "pubspec.yaml"));
                inputs.Add(platform switch
                {
                    ClientPlatform.WinX64 => Path.Combine(uiDir, "windows", "CMakeLists.txt"),
                    ClientPlatform.LinuxX64 => Path.Combine(uiDir, "linux", "CMakeLists.txt"),
                    ClientPlatform.OsxArm64 => Path.Combine(uiDir, "macos", "Runner.xcodeproj", "project.pbxproj"),
                    _ => throw new ArgumentOutOfRangeException(nameof(platform)),
                });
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
            // Sovereign OS boots IntoChat.OS.Kernel directly as PID 1 (/sbin/init) paired with ui/drm/intochat_drm_shell;
            // it never stages IntoChat.OS.Desktop or Velopack.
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
        var isWindows = options.Platform == ClientPlatform.WinX64;
        var bundleRoot = options.ResolveBundleDir();
        if (Directory.Exists(bundleRoot))
        {
            Directory.Delete(bundleRoot, recursive: true);
        }

        var layout = new OsBundleLayout(bundleRoot, options.Platform);
        Directory.CreateDirectory(layout.RootDir);
        Directory.CreateDirectory(layout.KernelDir);
        Directory.CreateDirectory(layout.UnitHostDir);
        Directory.CreateDirectory(layout.ShellDir);

        var desktopProj = Path.Combine(options.RepoRoot, "src", "IntoChat.OS.Desktop", "IntoChat.OS.Desktop.csproj");
        var kernelProj = Path.Combine(options.RepoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj");
        var sandboxProj = Path.Combine(options.RepoRoot, "src", "IntoChat.OS.Sandbox", "IntoChat.OS.Sandbox.csproj");

        if (isWindows)
        {
            await PublishDotnetAsync(desktopProj, options.Configuration, rid, layout.RootDir, options.RepoRoot, cancellationToken);
            await WriteShimAsync(Path.Combine(layout.RootDir, "intochat.cmd"), "@echo off\r\n\"%~dp0IntoChat.OS.Desktop.exe\" %*\r\n", Encoding.ASCII, isWindows: true, cancellationToken);
        }
        else
        {
            await PublishDotnetAsync(desktopProj, options.Configuration, rid, layout.RootDir, options.RepoRoot, cancellationToken, "--self-contained", "-p:PublishAot=false", "-p:PublishSingleFile=true");
            SetExecutableIfPosix(Path.Combine(layout.RootDir, "IntoChat.OS.Desktop"));
            await WriteShimAsync(Path.Combine(layout.RootDir, "intochat"), "#!/bin/sh\nSCRIPT_DIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\nexec \"$SCRIPT_DIR/IntoChat.OS.Desktop\" \"$@\"\n", Utf8NoBom, isWindows: false, cancellationToken);
        }

        await PublishDotnetAsync(kernelProj, options.Configuration, rid, layout.KernelDir, options.RepoRoot, cancellationToken, "--self-contained", "-p:PublishReadyToRun=true");
        SetExecutableIfPosix(Path.Combine(layout.KernelDir, "IntoChat.OS.Kernel"));

        await PublishDotnetAsync(sandboxProj, options.Configuration, rid, layout.UnitHostDir, options.RepoRoot, cancellationToken, "--self-contained", "-p:PublishReadyToRun=true");
        if (isWindows)
        {
            await WriteShimAsync(Path.Combine(layout.UnitHostDir, "IntoChat.OS.UnitHost.cmd"), "@echo off\r\n\"%~dp0IntoChat.OS.Sandbox.exe\" --unit-host %*\r\n", Encoding.ASCII, isWindows: true, cancellationToken);
        }
        else
        {
            SetExecutableIfPosix(Path.Combine(layout.UnitHostDir, "IntoChat.OS.Sandbox"));
            await WriteShimAsync(Path.Combine(layout.UnitHostDir, "IntoChat.OS.UnitHost"), "#!/bin/sh\nSCRIPT_DIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\nexec \"$SCRIPT_DIR/IntoChat.OS.Sandbox\" --unit-host \"$@\"\n", Utf8NoBom, isWindows: false, cancellationToken);
        }

        if (!options.SkipFlutter)
        {
            await BuildFlutterDesktopShellAsync(Path.Combine(options.RepoRoot, "ui"), layout.ShellDir, options.Platform, cancellationToken);
        }

        return layout;
    }

    private static Task PublishDotnetAsync(string project, string configuration, string rid, string outputDir, string repoRoot, CancellationToken ct, params ReadOnlySpan<string> extraArgs)
        => RunCheckedAsync("dotnet", ["publish", project, "-c", configuration, "-r", rid, "-o", outputDir, "-p:CodeGraphRefresh=false", "-p:DebugType=none", "--nologo", .. extraArgs], repoRoot, ct);

    private static async Task WriteShimAsync(string path, string content, Encoding encoding, bool isWindows, CancellationToken ct)
    {
        await File.WriteAllTextAsync(path, content, encoding, ct);
        if (!isWindows) { SetExecutableIfPosix(path); }
    }

    private static async Task BuildFlutterDesktopShellAsync(string uiDir, string shellDir, ClientPlatform platform, CancellationToken cancellationToken)
    {
        var toolchain = new FlutterToolchain(uiDir);
        switch (platform)
        {
            case ClientPlatform.WinX64:
                {
                    var outDir = await toolchain.BuildWindowsDesktopAsync(release: true, cancellationToken);
                    CopyDirectoryPreservingLinks(outDir, shellDir);
                    break;
                }
            case ClientPlatform.LinuxX64:
                {
                    var outDir = await toolchain.BuildLinuxDesktopAsync(release: true, cancellationToken);
                    CopyDirectoryPreservingLinks(outDir, shellDir);
                    SetExecutableIfPosix(Path.Combine(shellDir, "intochat_os_flutter"));
                    break;
                }
            case ClientPlatform.OsxArm64:
                {
                    var appBundle = await toolchain.BuildMacOsDesktopAsync(release: true, cancellationToken);
                    var destApp = Path.Combine(shellDir, "intochat_os_flutter.app");
                    CopyDirectoryPreservingLinks(appBundle, destApp);
                    SetExecutableIfPosix(Path.Combine(destApp, "Contents", "MacOS", "intochat_os_flutter"));
                    break;
                }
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
                Directory.CreateSymbolicLink(dest, linkTarget);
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
