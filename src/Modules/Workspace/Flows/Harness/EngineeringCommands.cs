using System.Diagnostics;
using System.Globalization;
using System.Security;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Log;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Logging;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

// What an engineering command is allowed to reach. A coder CLI talks to its model provider; a build or a test run
// executes code the coder just wrote, so it gets no network at all.
internal enum EngineeringCommandKind
{
    Coder = 0,
    Build = 1,
}

// One coder or build command inside a worktree. WorkingDirectory, when given, is an absolute path under WorktreeRoot.
internal sealed record EngineeringCommand(
    EngineeringCommandKind Kind,
    string Executable,
    IReadOnlyList<string> Arguments,
    string WorktreeRoot,
    string? WorkingDirectory = null,
    TimeSpan Timeout = default);

internal sealed record EngineeringCommandResult(
    int ExitCode,
    string StdOut,
    string StdErr,
    bool TimedOut,
    ConfinementMode Confinement,
    long DurationMs)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut;
}

// The one way the engineering pipeline starts a coder CLI or a dotnet/flutter command: through the Host's
// IConfinedProcessRunner (Job Object on Windows, bwrap or Seatbelt elsewhere), with the worktree as the only writable
// tree besides a per-command scratch home, and the network posture fixed by the command's kind.
internal sealed class EngineeringCommands(IConfinedProcessRunner runner, ILogger? logger = null)
{
    internal static readonly TimeSpan CoderTimeout = TimeSpan.FromMinutes(4);
    internal static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(3);

    // MSBuild starts a node per core and the test host starts its own children, so builds get room the 16-process
    // default of ConfinementSpec does not give them.
    internal const int CoderMaxProcesses = 64;
    internal const long CoderMaxMemoryBytes = 4L * 1024 * 1024 * 1024;
    internal const int BuildMaxProcesses = 128;
    internal const long BuildMaxMemoryBytes = 6L * 1024 * 1024 * 1024;

    private readonly ILogger _logger = logger ?? OsConsoleLog.For<EngineeringCommands>();

    public async Task<EngineeringCommandResult> RunAsync(EngineeringCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var scratch = Path.Combine(Path.GetTempPath(), "intochat-engineer", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var spec = BuildSpec(command, scratch, ResolveExecutable(command.Executable));

        using var activity = EngineerTelemetry.Source.StartActivity("engineer.command");
        activity?.SetTag("engineer.command.kind", command.Kind.ToString());
        activity?.SetTag("engineer.command.executable", command.Executable);
        activity?.SetTag("engineer.command.network", spec.Network.ToString());
        activity?.SetTag("engineer.command.sandbox_id", spec.SandboxId);

        try
        {
            var result = await runner.RunAsync(spec, ct).ConfigureAwait(false);
            var durationMs = (long)result.Duration.TotalMilliseconds;
            activity?.SetTag("engineer.command.confinement", result.EffectiveMode.ToString());
            activity?.SetTag("engineer.command.exit_code", result.ExitCode);
            activity?.SetTag("engineer.command.timed_out", result.TimedOut);
            activity?.SetTag("engineer.command.duration_ms", durationMs);
            if (result.TimedOut || result.ExitCode != 0)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.TimedOut ? "timed out" : "non-zero exit");
            }

            _logger.LogInformation(
                "Engineering {Kind} command {Executable} ran confined as {Confinement} with network {Network} in {DurationMs} ms: exit {ExitCode}, timed out {TimedOut} (sandbox {SandboxId})",
                command.Kind,
                command.Executable,
                result.EffectiveMode,
                spec.Network,
                durationMs,
                result.ExitCode,
                result.TimedOut,
                spec.SandboxId);

            var stdErr = result.TimedOut
                ? AppendLine(result.StandardError, string.Create(
                    CultureInfo.InvariantCulture,
                    $"Engineering command '{command.Executable}' timed out after {spec.EffectiveTimeout.TotalSeconds:0.#}s and was killed."))
                : result.StandardError;
            return new EngineeringCommandResult(
                result.TimedOut ? -1 : result.ExitCode,
                result.StandardOutput,
                stdErr,
                result.TimedOut,
                result.EffectiveMode,
                durationMs);
        }
        finally
        {
            TryDeleteScratch(scratch);
        }
    }

    internal static ConfinementSpec BuildSpec(EngineeringCommand command, string scratchDirectory, string resolvedExecutable)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(scratchDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(resolvedExecutable);
        ValidateExecutable(command.Executable);
        ArgumentNullException.ThrowIfNull(command.Arguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.WorktreeRoot);

        var root = PathConfinement.Normalize(command.WorktreeRoot);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Engineering worktree does not exist: {root}");
        }

        var workingDirectory = string.IsNullOrWhiteSpace(command.WorkingDirectory)
            ? root
            : PathConfinement.Normalize(command.WorkingDirectory);
        if (!PathConfinement.IsInside(workingDirectory, root))
        {
            throw new SecurityException($"Refusing engineering working directory outside the worktree: '{command.WorkingDirectory}'.");
        }

        foreach (var argument in command.Arguments)
        {
            if (!string.IsNullOrWhiteSpace(argument)
                && !argument.StartsWith('-')
                && Path.IsPathFullyQualified(argument)
                && !PathConfinement.IsInside(argument, root))
            {
                throw new SecurityException($"Refusing engineering argument outside the worktree: '{argument}'.");
            }
        }

        var isCoder = command.Kind == EngineeringCommandKind.Coder;
        var readOnly = ToolDirectories(resolvedExecutable);
        var readWrite = new List<string> { root, scratchDirectory };
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = BuildPath(resolvedExecutable),
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GCM_INTERACTIVE"] = "never",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            // A fresh DOTNET_CLI_HOME makes every command a dotnet first run, and a first run on Windows appends
            // <home>\.dotnet\tools to the user's PATH in the registry and creates the HTTPS development certificate.
            ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "0",
            ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "0",
            ["DOTNET_CLI_HOME"] = scratchDirectory,
        };

        if (isCoder)
        {
            // A coder CLI keeps its own sign-in under the user's home; it sees only its own state folders there.
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                environment["HOME"] = home;
                environment["USERPROFILE"] = home;
                foreach (var state in new[] { ".claude", ".claude.json", ".codex", ".config/claude" })
                {
                    var path = Path.Combine(home, state);
                    if (Directory.Exists(path) || File.Exists(path))
                    {
                        readWrite.Add(path);
                    }
                }
            }

            if (OperatingSystem.IsWindows())
            {
                environment["APPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                environment["LOCALAPPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            }
        }
        else
        {
            // A build's home is the scratch folder, so NuGet and the SDK write nothing into the worktree or the user's
            // profile; restore reads and fills the host's package cache, which is the one shared writable folder.
            environment["HOME"] = scratchDirectory;
            environment["USERPROFILE"] = scratchDirectory;
            environment["MSBUILDDISABLENODEREUSE"] = "1";
            var packages = NuGetPackagesFolder();
            if (packages is not null)
            {
                environment["NUGET_PACKAGES"] = packages;
                readWrite.Add(packages);
            }
        }

        return new ConfinementSpec(
            SandboxId: string.Create(CultureInfo.InvariantCulture, $"eng-{(isCoder ? "coder" : "build")}-{Guid.NewGuid():N}"),
            ExecutablePath: resolvedExecutable,
            Arguments: [.. command.Arguments],
            WorkingDirectory: workingDirectory,
            ReadOnlyPaths: readOnly,
            ReadWritePaths: [.. readWrite.Distinct(PathComparer)],
            CleanEnvironment: environment,
            Network: isCoder ? NetworkPolicy.PublicInternetOnly : NetworkPolicy.None,
            MaxMemoryBytes: isCoder ? CoderMaxMemoryBytes : BuildMaxMemoryBytes,
            MaxProcesses: isCoder ? CoderMaxProcesses : BuildMaxProcesses,
            Timeout: command.Timeout > TimeSpan.Zero ? command.Timeout : isCoder ? CoderTimeout : BuildTimeout);
    }

    // Resolves a bare tool name against the host PATH, the way a shell would, so the confined child starts the same
    // binary the user would get. An unresolved name stays bare and fails at launch.
    internal static string ResolveExecutable(string executable)
    {
        ValidateExecutable(executable);
        var name = executable.Trim();
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat", string.Empty] : [string.Empty];
        foreach (var directory in HostPathDirectories())
        {
            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(
                    directory,
                    extension.Length > 0 && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name : name + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return name;
    }

    private static void ValidateExecutable(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        var trimmed = executable.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Any(char.IsControl))
        {
            throw new SecurityException($"An engineering command executable must be a bare tool name, got '{executable}'.");
        }
    }

    // The folder the tool lives in and, for a symlinked launcher (~/.local/bin/claude), the folder it points at, so a
    // namespace sandbox can see the binary it is asked to run.
    private static string[] ToolDirectories(string resolvedExecutable)
    {
        if (!Path.IsPathFullyQualified(resolvedExecutable))
        {
            return [];
        }

        var directories = new List<string>();
        AddDirectoryOf(resolvedExecutable, directories);
        try
        {
            if (File.ResolveLinkTarget(resolvedExecutable, returnFinalTarget: true) is { } target)
            {
                AddDirectoryOf(target.FullName, directories);
            }
        }
        catch (IOException ex)
        {
            OsConsoleLog.For<EngineeringCommands>().LogSwallowed(ex, $"Could not follow the launcher link '{resolvedExecutable}'; the launch reports it.");
        }

        return [.. directories.Distinct(PathComparer)];
    }

    private static void AddDirectoryOf(string file, List<string> directories)
    {
        if (Path.GetDirectoryName(file) is { Length: > 0 } directory && Directory.Exists(directory))
        {
            directories.Add(PathConfinement.Normalize(directory));
        }
    }

    private static string BuildPath(string resolvedExecutable)
    {
        var directories = new List<string>();
        if (Path.IsPathFullyQualified(resolvedExecutable) && Path.GetDirectoryName(resolvedExecutable) is { Length: > 0 } toolDirectory)
        {
            directories.Add(toolDirectory);
        }

        directories.AddRange(HostPathDirectories());
        return string.Join(Path.PathSeparator, directories.Distinct(PathComparer));
    }

    private static IEnumerable<string> HostPathDirectories()
        => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static directory => directory.Trim('"'))
            .Where(static directory => directory.Length > 0);

    private static string? NuGetPackagesFolder()
    {
        var configured = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured))
        {
            Directory.CreateDirectory(configured);
            return PathConfinement.Normalize(configured);
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
        {
            return null;
        }

        var packages = Path.Combine(home, ".nuget", "packages");
        Directory.CreateDirectory(packages);
        return packages;
    }

    private static string AppendLine(string text, string line)
        => string.IsNullOrWhiteSpace(text) ? line : text.TrimEnd() + Environment.NewLine + line;

    private void TryDeleteScratch(string scratch)
    {
        try
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogSwallowed(ex, $"Could not remove engineering scratch folder '{scratch}'.");
        }
    }

    private static StringComparer PathComparer
        => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}

internal static class EngineerTelemetry
{
    public const string SourceName = "IntoChat.OS.Engineer";

    public static readonly System.Diagnostics.ActivitySource Source = new(SourceName);
}
