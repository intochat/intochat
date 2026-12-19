using System.Diagnostics;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal static class FlutterHostLaunch
{
    private const string ShellPackageDirectoryName = "shell";
    private const string DefaultFlutterCommand = "flutter";

    internal sealed record Result(
        string Command,
        string WorkingDirectory,
        string[] Args,
        string? DeviceTarget = null);

    internal static Result Resolve(
        FlutterHostKind kind,
        string packageRoot,
        FlutterHostOptions options,
        IConfiguration? configuration = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageRoot);
        ArgumentNullException.ThrowIfNull(options);
        return kind switch
        {
            FlutterHostKind.Window => ResolveWindow(packageRoot, options, configuration),
            FlutterHostKind.Web => ResolveWeb(packageRoot, options, configuration),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    internal static string? ResolveWebPackageDirectory(string packageRoot)
        => ResolvePackageDirectory(packageRoot, HasWebMarkers);

    internal static string NormalizeDriveLetter(string path)
        => OperatingSystem.IsWindows() && path.Length >= 2 && path[1] == ':' && char.IsAsciiLetterLower(path[0])
            ? string.Concat(char.ToUpperInvariant(path[0]).ToString(), path.AsSpan(1))
            : path;

    internal static string ResolveFlutterCommand(FlutterHostOptions options, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (TryConfiguredCommand(options.FlutterCommand, out var fromOptions))
        {
            return fromOptions;
        }

        var fromConfigRaw = configuration is null ? null : FlutterHostOptions.Overlay(new FlutterHostOptions(), configuration).FlutterCommand;
        if (TryConfiguredCommand(fromConfigRaw, out var fromConfig))
        {
            return fromConfig;
        }

        if (TryConfiguredCommand(Environment.GetEnvironmentVariable(ShellNames.FlutterCommandEnvironmentVariable), out var fromEnv))
        {
            return fromEnv;
        }

        var flutterRoot = Environment.GetEnvironmentVariable("FLUTTER_ROOT");
        var flutterBin = string.IsNullOrWhiteSpace(flutterRoot) ? null : Path.Combine(flutterRoot.Trim().Trim('"'), "bin");
        return ExecutableLocator.TryResolve(DefaultFlutterCommand, out var fromPath, flutterBin) ? fromPath : DefaultFlutterCommand;
    }

    private static Result ResolveWindow(string packageRoot, FlutterHostOptions options, IConfiguration? configuration)
    {
        var deviceTarget = string.IsNullOrWhiteSpace(options.DeviceTarget)
            || string.Equals(options.DeviceTarget, ShellNames.DefaultDeviceTarget, StringComparison.OrdinalIgnoreCase)
            ? ShellNames.CurrentHostDeviceTarget
            : options.DeviceTarget;
        var workDir = ResolvePackageDirectory(packageRoot, dir => HasWindowMarkers(dir, deviceTarget))
            ?? throw new InvalidOperationException($"Window Flutter host needs lib/main.dart and a '{deviceTarget}/' folder under '{packageRoot}'.");
        if (string.Equals(deviceTarget, "windows", StringComparison.OrdinalIgnoreCase))
        {
            HealWindowsEphemeral(workDir, deviceTarget);
        }

        List<string> args = ["run", "-d", deviceTarget];
        if (options.ReleaseBuild)
        {
            args.Add("--release");
        }

        return new Result(ResolveFlutterCommand(options, configuration), workDir, [.. args], deviceTarget);
    }

    private static Result ResolveWeb(string packageRoot, FlutterHostOptions options, IConfiguration? configuration)
    {
        var deviceTarget = string.IsNullOrWhiteSpace(options.DeviceTarget)
            || string.Equals(options.DeviceTarget, ShellNames.DefaultDeviceTarget, StringComparison.OrdinalIgnoreCase)
            || string.Equals(options.DeviceTarget, "windows", StringComparison.OrdinalIgnoreCase)
            || string.Equals(options.DeviceTarget, "macos", StringComparison.OrdinalIgnoreCase)
            || string.Equals(options.DeviceTarget, "linux", StringComparison.OrdinalIgnoreCase)
            ? ShellNames.DefaultWebDeviceTarget
            : options.DeviceTarget;
        var workDir = ResolveWebPackageDirectory(packageRoot)
            ?? throw new InvalidOperationException($"Web Flutter host needs lib/main.dart and a 'web/' folder under '{packageRoot}'. Use {nameof(ShellHostingExtensions.RunDesktopApp)}() for Windows chrome.");
        List<string> args = ["run", "-d", deviceTarget];
        if (string.Equals(deviceTarget, ShellNames.DefaultWebDeviceTarget, StringComparison.OrdinalIgnoreCase))
        {
            args.Add("--release");
        }

        args.Add($"--web-hostname={ShellNames.FlutterWebHostname}");
        return new Result(ResolveFlutterCommand(options, configuration), workDir, [.. args], deviceTarget);
    }

    private static string? ResolvePackageDirectory(string packageRoot, Func<string, bool> matches)
    {
        foreach (var candidate in new[]
        {
            packageRoot,
            Path.Combine(packageRoot, ShellPackageDirectoryName),
            Path.Combine(packageRoot, "..", ShellPackageDirectoryName),
        })
        {
            var full = Path.GetFullPath(candidate);
            if (matches(full))
            {
                return NormalizeDriveLetter(full);
            }
        }

        return null;
    }

    private static bool HasWindowMarkers(string workingDirectory, string deviceTarget)
        => File.Exists(Path.Combine(workingDirectory, "lib", "main.dart"))
            && Directory.Exists(Path.Combine(workingDirectory, deviceTarget));

    private static bool HasWebMarkers(string workingDirectory)
        => File.Exists(Path.Combine(workingDirectory, "lib", "main.dart"))
            && Directory.Exists(Path.Combine(workingDirectory, ShellNames.WebPlatformDirectoryName))
            && File.Exists(Path.Combine(workingDirectory, ShellNames.WebPlatformDirectoryName, "index.html"));

    private static void HealWindowsEphemeral(string workingDirectory, string deviceTarget)
    {
        var ephemeralDir = Path.Combine(workingDirectory, deviceTarget, "flutter", "ephemeral");
        HealStaleCmakeConfig(workingDirectory, deviceTarget, ephemeralDir);
        HealBrokenSymlinks(ephemeralDir);
        HealMissingEngineArtifacts(workingDirectory, ephemeralDir);
    }

    private static void HealStaleCmakeConfig(string workingDirectory, string deviceTarget, string ephemeralDir)
    {
        var generatedConfig = Path.Combine(ephemeralDir, "generated_config.cmake");
        if (!File.Exists(generatedConfig))
        {
            return;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var expectedBackslash = $"\"PROJECT_DIR={workingDirectory.Replace("\\", "\\\\", StringComparison.Ordinal)}\"";
        var expectedSlash = $"\"PROJECT_DIR={workingDirectory.Replace('\\', '/')}\"";
        var config = File.ReadAllText(generatedConfig);
        if (config.Contains(expectedBackslash, comparison) || config.Contains(expectedSlash, comparison))
        {
            return;
        }

        DeleteDirectoryIfExists(ephemeralDir);
        DeleteDirectoryIfExists(Path.Combine(workingDirectory, "build", deviceTarget));
    }

    private static void HealBrokenSymlinks(string ephemeralDir)
    {
        var symlinksDir = Path.Combine(ephemeralDir, ".plugin_symlinks");
        if (!Directory.Exists(symlinksDir))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateDirectories(symlinksDir))
        {
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) == 0)
            {
                Directory.Delete(symlinksDir, recursive: true);
                break;
            }
        }
    }

    private static void HealMissingEngineArtifacts(string workingDirectory, string ephemeralDir)
    {
        var engineDll = Path.Combine(ephemeralDir, "flutter_windows.dll");
        var wrapperSource = Path.Combine(ephemeralDir, "cpp_client_wrapper", "core_implementations.cc");
        if (File.Exists(engineDll) && File.Exists(wrapperSource))
        {
            return;
        }

        TryDeleteFile(Path.Combine(workingDirectory, "build", ".last_build_id"));
        TryDeleteDirectory(Path.Combine(workingDirectory, ".dart_tool", "flutter_build"));
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException ex)
        {
            Trace.TraceWarning($"Skipping concurrently removed or locked Flutter build marker '{path}': {ex.Message}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            DeleteDirectoryIfExists(path);
        }
        catch (IOException ex)
        {
            Trace.TraceWarning($"Skipping concurrently removed or locked Flutter build cache '{path}': {ex.Message}");
        }
    }

    private static bool TryConfiguredCommand(string? value, out string command)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            command = string.Empty;
            return false;
        }

        command = value.Trim().Trim('"');
        return true;
    }
}
