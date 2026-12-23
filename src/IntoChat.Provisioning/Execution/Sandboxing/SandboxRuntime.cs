using IntoChat.Host.Execution;
using IntoChat.Software;

namespace IntoChat.Host.Provisioning;

public interface ISandboxRuntime
{
    SandboxExecutionPlan ResolvePlan(
        SoftwareDescriptor descriptor,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null,
        IReadOnlyDictionary<string, string>? cleanEnvironment = null);

    Task<ConfinedProcessResult> RunAsync(
        SoftwareDescriptor descriptor,
        string executablePath,
        IReadOnlyList<string> arguments,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null,
        CancellationToken cancellationToken = default);

    ConfinedProcessSession StartSession(
        SoftwareDescriptor descriptor,
        string executablePath,
        IReadOnlyList<string> arguments,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null);
}

public sealed class TieredSandboxRuntime(
    ISandboxProvider provider,
    IConfinedProcessRunner runner) : ISandboxRuntime
{
    public SandboxExecutionPlan ResolvePlan(
        SoftwareDescriptor descriptor,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null,
        IReadOnlyDictionary<string, string>? cleanEnvironment = null)
        => provider.Resolve(descriptor, worktreeDirectory, loopbackProxyUri, cleanEnvironment);

    public Task<ConfinedProcessResult> RunAsync(
        SoftwareDescriptor descriptor,
        string executablePath,
        IReadOnlyList<string> arguments,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null,
        CancellationToken cancellationToken = default)
        => runner.RunAsync(BuildSpec(descriptor, executablePath, arguments, worktreeDirectory, loopbackProxyUri), cancellationToken);

    public ConfinedProcessSession StartSession(
        SoftwareDescriptor descriptor,
        string executablePath,
        IReadOnlyList<string> arguments,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null)
        => runner.StartSession(BuildSpec(descriptor, executablePath, arguments, worktreeDirectory, loopbackProxyUri));

    private ConfinementSpec BuildSpec(
        SoftwareDescriptor descriptor,
        string executablePath,
        IReadOnlyList<string> arguments,
        string worktreeDirectory,
        Uri? loopbackProxyUri)
    {
        var plan = provider.Resolve(descriptor, worktreeDirectory, loopbackProxyUri);
        return new ConfinementSpec(
            SandboxId: descriptor.Id.FullName,
            ExecutablePath: executablePath,
            Arguments: arguments,
            WorkingDirectory: plan.WorkingDirectory,
            ReadOnlyPaths: plan.ReadOnly ? [plan.WorkingDirectory] : [],
            ReadWritePaths: plan.ReadOnly ? [] : [plan.WorkingDirectory],
            CleanEnvironment: plan.Environment,
            Network: loopbackProxyUri is not null ? NetworkPolicy.LoopbackOnly : NetworkPolicy.None);
    }
}
