using IntoChat.Boot.Contracts;
using IntoChat.Host.Execution;
using IntoChat.Software;

namespace IntoChat.Host.Provisioning;

public sealed record SandboxExecutionPlan(
    SoftwareIsolation EffectiveIsolation,
    string? ContainerRuntime,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment,
    bool KillWithParent,
    bool ReadOnly);

public interface ISandboxProvider
{
    SandboxExecutionPlan Resolve(
        SoftwareDescriptor descriptor,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null,
        IReadOnlyDictionary<string, string>? cleanEnvironment = null);
}

public sealed class TieredSandboxProvider : ISandboxProvider
{
    private readonly Func<string, bool> _commandAvailable;

    public TieredSandboxProvider(Func<string, bool>? commandAvailable = null)
    {
        _commandAvailable = commandAvailable ?? IsExecutableOnPath;
    }

    public SandboxExecutionPlan Resolve(
        SoftwareDescriptor descriptor,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null,
        IReadOnlyDictionary<string, string>? cleanEnvironment = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeDirectory);

        var env = BuildConfinedEnvironment(descriptor, worktreeDirectory, loopbackProxyUri, cleanEnvironment);
        if (descriptor.Isolation == SoftwareIsolation.DevContainer)
        {
            var runtime = DetectContainerRuntime();
            if (runtime is not null)
            {
                return new SandboxExecutionPlan(SoftwareIsolation.DevContainer, runtime, worktreeDirectory, env, true, false);
            }
            if (descriptor.AllowOsNativeFallback)
            {
                return new SandboxExecutionPlan(SoftwareIsolation.OsNativeSandbox, null, worktreeDirectory, env, true, false);
            }
            return new SandboxExecutionPlan(SoftwareIsolation.HostReadOnly, null, worktreeDirectory, env, true, true);
        }

        var readOnly = descriptor.Isolation == SoftwareIsolation.HostReadOnly;
        return new SandboxExecutionPlan(descriptor.Isolation, null, worktreeDirectory, env, true, readOnly);
    }

    private string? DetectContainerRuntime()
    {
        if (_commandAvailable("docker")) { return "docker"; }
        if (_commandAvailable("podman")) { return "podman"; }
        return null;
    }

    private static IReadOnlyDictionary<string, string> BuildConfinedEnvironment(
        SoftwareDescriptor descriptor,
        string worktreeDirectory,
        Uri? loopbackProxyUri,
        IReadOnlyDictionary<string, string>? cleanEnvironment)
    {
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (cleanEnvironment is not null)
        {
            foreach (var (k, v) in cleanEnvironment) { merged[k] = v; }
        }
        if (loopbackProxyUri is not null)
        {
            var proxy = loopbackProxyUri.AbsoluteUri;
            merged["HTTP_PROXY"] = proxy;
            merged["HTTPS_PROXY"] = proxy;
            merged["NO_PROXY"] = "localhost,127.0.0.1,::1";
        }
        var tempDir = Path.Combine(worktreeDirectory, ".intochat-tmp");
        var spec = new ConfinementSpec(
            descriptor.Id.FullName,
            descriptor.Mcp?.CommandOrEndpoint ?? string.Empty,
            descriptor.Mcp?.Arguments ?? [],
            worktreeDirectory,
            [],
            [worktreeDirectory],
            merged);
        return OperatingSystem.IsWindows()
            ? ConfinedEnvironmentBuilder.BuildCleanWindowsDictionary(spec, tempDir)
            : ConfinedEnvironmentBuilder.BuildCleanPosixDictionary(spec, tempDir);
    }

    private static bool IsExecutableOnPath(string command)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) { return false; }
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat", string.Empty] : [string.Empty];
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var ext in extensions)
            {
                if (File.Exists(Path.Combine(dir.Trim(), command + ext))) { return true; }
            }
        }
        return false;
    }
}
