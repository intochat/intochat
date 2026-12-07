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
            await RunCheckedAsync("dotnet", [
                "publish", desktopProj,
                "-c", options.Configuration,
                "-r", rid,
                "-o", layout.RootDir,
                "-p:CodeGraphRefresh=false",
                "-p:DebugType=none",
                "--nologo",
            ], options.RepoRoot, cancellationToken);

            await File.WriteAllTextAsync(
                Path.Combine(layout.RootDir, "intochat.cmd"),
                "@echo off\r\n\"%~dp0IntoChat.OS.Desktop.exe\" %*\r\n",
                Encoding.ASCII,
                cancellationToken);
        }
        else
        {
            await RunCheckedAsync("dotnet", [
                "publish", desktopProj,
                "-c", options.Configuration,
                "-r", rid,
                "--self-contained",
                "-p:PublishAot=false",
                "-p:PublishSingleFile=true",
                "-p:CodeGraphRefresh=false",
                "-p:DebugType=none",
                "-o", layout.RootDir,
                "--nologo",
            ], options.RepoRoot, cancellationToken);

            var shimPath = Path.Combine(layout.RootDir, "intochat");
            await File.WriteAllTextAsync(
                shimPath,
                "#!/bin/sh\nSCRIPT_DIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\nexec \"$SCRIPT_DIR/IntoChat.OS.Desktop\" \"$@\"\n",
                Utf8NoBom,
                cancellationToken);
            SetExecutableIfPosix(Path.Combine(layout.RootDir, "IntoChat.OS.Desktop"));
            SetExecutableIfPosix(shimPath);
        }

        await RunCheckedAsync("dotnet", [
            "publish", kernelProj,
            "-c", options.Configuration,
            "-r", rid,
            "--self-contained",
            "-o", layout.KernelDir,
            "-p:PublishReadyToRun=true",
            "-p:CodeGraphRefresh=false",
            "-p:DebugType=none",
            "--nologo",
        ], options.RepoRoot, cancellationToken);

        if (!isWindows)
        {
            SetExecutableIfPosix(Path.Combine(layout.KernelDir, "IntoChat.OS.Kernel"));
        }

        await RunCheckedAsync("dotnet", [
            "publish", sandboxProj,
            "-c", options.Configuration,
            "-r", rid,
            "--self-contained",
            "-o", layout.UnitHostDir,
            "-p:PublishReadyToRun=true",
            "-p:CodeGraphRefresh=false",
            "-p:DebugType=none",
            "--nologo",
        ], options.RepoRoot, cancellationToken);

        if (isWindows)
        {
            await File.WriteAllTextAsync(
                Path.Combine(layout.UnitHostDir, "IntoChat.OS.UnitHost.cmd"),
                "@echo off\r\n\"%~dp0IntoChat.OS.Sandbox.exe\" --unit-host %*\r\n",
                Encoding.ASCII,
                cancellationToken);
        }
        else
        {
            var unitShim = Path.Combine(layout.UnitHostDir, "IntoChat.OS.UnitHost");
            await File.WriteAllTextAsync(
                unitShim,
                "#!/bin/sh\nSCRIPT_DIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\nexec \"$SCRIPT_DIR/IntoChat.OS.Sandbox\" --unit-host \"$@\"\n",
                Utf8NoBom,
                cancellationToken);
            SetExecutableIfPosix(Path.Combine(layout.UnitHostDir, "IntoChat.OS.Sandbox"));
            SetExecutableIfPosix(unitShim);
        }

        if (!options.SkipFlutter)
        {
            await BuildFlutterDesktopShellAsync(Path.Combine(options.RepoRoot, "ui"), layout.ShellDir, options.Platform, cancellationToken);
        }

        return layout;
    }

    private static async Task BuildFlutterDesktopShellAsync(string uiDir, string shellDir, ClientPlatform platform, CancellationToken cancellationToken)
    {
        var flutter = OperatingSystem.IsWindows() ? "flutter.bat" : "flutter";
        switch (platform)
        {
            case ClientPlatform.WinX64:
                {
                    await RunCheckedAsync(flutter, ["build", "windows", "--release"], uiDir, cancellationToken);
                    var outDir = Path.Combine(uiDir, "build", "windows", "x64", "runner", "Release");
                    RequireDirectory(outDir, "Flutter Windows desktop build");
                    CopyDirectoryPreservingLinks(outDir, shellDir);
                    break;
                }
            case ClientPlatform.LinuxX64:
                {
                    await RunCheckedAsync(flutter, ["build", "linux", "--release"], uiDir, cancellationToken);
                    var outDir = Path.Combine(uiDir, "build", "linux", "x64", "release", "bundle");
                    RequireDirectory(outDir, "Flutter Linux desktop build");
                    CopyDirectoryPreservingLinks(outDir, shellDir);
                    SetExecutableIfPosix(Path.Combine(shellDir, "intochat_os_flutter"));
                    break;
                }
            case ClientPlatform.OsxArm64:
                {
                    await RunCheckedAsync(flutter, ["build", "macos", "--release"], uiDir, cancellationToken);
                    var appBundle = Path.Combine(uiDir, "build", "macos", "Build", "Products", "Release", "intochat_os_flutter.app");
                    RequireDirectory(appBundle, "Flutter macOS desktop build");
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

    internal static async Task RunCheckedAsync(
        string fileName,
        IReadOnlyList<string> args,
        string workingDirectory,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? forwardEnv = null)
    {
        var result = await HostProcess.RunAsync(new HostProcessRequest(fileName, args)
        {
            WorkingDirectory = workingDirectory,
            InheritConsole = true,
            CreateNoWindow = false,
            Forward = forwardEnv ?? [],
        }, cancellationToken);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"Command '{fileName} {string.Join(' ', args)}' failed with exit code {result.ExitCode}.");
        }
    }

    private static void RequireDirectory(string path, string description)
    {
        if (!Directory.Exists(path))
        {
            throw new InvalidOperationException($"{description} output directory not found at '{path}'.");
        }
    }
}
