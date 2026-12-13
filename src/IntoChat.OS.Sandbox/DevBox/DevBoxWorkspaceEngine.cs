using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Workspace.DevBox;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed class DevBoxWorkspaceEngine(
    IDevBoxRoslynEngine roslynEngine,
    DevBoxAspireSupervisor aspireSupervisor,
    TimeProvider clock,
    ILogger<DevBoxWorkspaceEngine> logger)
{
    private readonly DevBoxWorkspaceCore _core = new(
        allowExplicitLocalOwnerRoot: false,
        runProcess: RunHostProcessAsync,
        getRoslynEngine: () => roslynEngine,
        aspire: new DevBoxAspireHooks(
            aspireSupervisor.StartAsync,
            aspireSupervisor.StopAsync,
            aspireSupervisor.GetResources,
            aspireSupervisor.GetTraces,
            aspireSupervisor.GetLogs),
        clock: clock,
        logger: logger);

    public Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct)
        => _core.ExecuteAsync(request, ct);

    private static Task<HostProcessResult> RunHostProcessAsync(
        string executable,
        string[] args,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment,
        TimeSpan timeout,
        CancellationToken ct)
        => HostProcess.RunAsync(new HostProcessRequest(executable, args)
        {
            WorkingDirectory = workingDirectory,
            Environment = environment,
            Timeout = timeout,
        }, ct);
}
