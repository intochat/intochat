using System.Runtime.CompilerServices;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Host;
using IntoChat.Host.Machine;
using IntoChat.Invocation;
using IntoChat.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Execution;

internal static class ShellBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IShell>(
            "os.shell",
            static (sp, id) => new ShellNeuron(id, sp, sp.GetService<MachineId>()));
    }
}

internal sealed class ShellNeuron(NeuronId id, IServiceProvider services, MachineId? machineId = null)
    : OsServiceBase(id, services), IShell
{
    private const int MaxOutputChars = 20_000;
    private const int MaxTimeoutSeconds = 270;

    private IHostAccess Access => Get<IHostAccess>(new NeuronId(Id.Brain, "host.access", $"{Id.Brain.Value}:{machineId?.Value ?? "local"}"));

    public async Task<ShellRunResult> Run(
        string command,
        string? shell = null,
        string? workingDirectory = null,
        Dictionary<string, string>? environment = null,
        int timeoutSeconds = 60,
        bool background = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var caller = RequireSameBrain();
        var cwd = await ResolveWorkingDirectoryAsync(caller.Conversation, workingDirectory).ConfigureAwait(true);
        var (mode, exe, args) = ResolveShellCommand(command, shell);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, MaxTimeoutSeconds));
        var request = new HostProcessRequest(exe, args)
        {
            WorkingDirectory = cwd,
            Environment = environment,
            Timeout = timeout,
            KillWithParent = true,
        };

        try
        {
            var result = await HostProcess.RunAsync(request, cancellationToken).ConfigureAwait(true);
            return new ShellRunResult(
                result.ExitCode,
                Clip(result.Output),
                Clip(result.Error),
                TimedOut: false,
                WorkId: null,
                ResolvedShell: mode,
                Backgrounded: false);
        }
        catch (TimeoutException ex)
        {
            return new ShellRunResult(
                ExitCode: -1,
                StandardOutput: string.Empty,
                StandardError: Clip(ex.Message),
                TimedOut: true,
                WorkId: null,
                ResolvedShell: mode,
                Backgrounded: false);
        }
    }

    public Task<ShellWhichResult> Which(string command, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        _ = RequireSameBrain();
        var found = ExecutableLocator.TryResolve(command, out var resolvedPath);
        return Task.FromResult(new ShellWhichResult(command.Trim(), found, found ? resolvedPath : null));
    }

    private async Task<string> ResolveWorkingDirectoryAsync(string? conversationId, string? workingDirectory)
    {
        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            return await Access.AuthorizePath(conversationId, workingDirectory, writeAccess: true).ConfigureAwait(true);
        }

        var roots = await Access.EffectiveRoots(conversationId, writeAccess: true).ConfigureAwait(true);
        return roots.Length > 0
            ? await Access.AuthorizePath(conversationId, roots[0], writeAccess: true).ConfigureAwait(true)
            : throw new ConfinementDenied(ConfinementReason.Outside);
    }

    private static (string Mode, string Executable, string[] Arguments) ResolveShellCommand(string command, string? requested)
    {
        var mode = string.IsNullOrWhiteSpace(requested) ? DetectDefaultShell() : requested.Trim().ToLowerInvariant();
        return mode switch
        {
            "exec" => BuildExec(command),
            "pwsh" => ("pwsh", ExecutableLocator.Resolve("pwsh"), ["-NoProfile", "-NonInteractive", "-Command", command]),
            "powershell" => ("powershell", ExecutableLocator.Resolve("powershell"), ["-NoProfile", "-NonInteractive", "-Command", command]),
            "cmd" or "cmd.exe" => ("cmd", ExecutableLocator.Resolve("cmd.exe"), ["/d", "/c", command]),
            "bash" => ("bash", ExecutableLocator.Resolve("bash"), ["-c", command]),
            "zsh" => ("zsh", ExecutableLocator.Resolve("zsh"), ["-c", command]),
            "sh" => ("sh", "/bin/sh", ["-c", command]),
            _ => throw new ArgumentException($"Unsupported shell mode '{mode}'.", nameof(requested)),
        };
    }

    private static (string Mode, string Executable, string[] Arguments) BuildExec(string command)
    {
        var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            throw new ArgumentException("Executable command cannot be empty.", nameof(command));
        }

        return ("exec", ExecutableLocator.Resolve(parts[0]), parts[1..]);
    }

    private static string DetectDefaultShell()
    {
        string[] candidates = OperatingSystem.IsWindows() ? ["pwsh", "powershell", "cmd"] : ["bash", "zsh", "sh"];
        foreach (var candidate in candidates)
        {
            if (ExecutableLocator.TryResolve(candidate, out _))
            {
                return candidate;
            }
        }

        return OperatingSystem.IsWindows() ? "cmd" : "sh";
    }

    private static string Clip(string text)
        => text.Length <= MaxOutputChars ? text : text[..MaxOutputChars];
}
