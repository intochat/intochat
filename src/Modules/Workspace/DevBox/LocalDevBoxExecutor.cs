using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class LocalDevBoxExecutor(
    IProcessRunner processes,
    IServiceProvider services,
    DevBoxAspireLocalSupervisor aspireSupervisor,
    TimeProvider clock,
    ILogger<LocalDevBoxExecutor> logger) : ILocalDevBoxExecutor
{
    private readonly DevBoxWorkspaceCore _core = new(
        allowExplicitLocalOwnerRoot: true,
        runProcess: (executable, args, workingDirectory, environment, timeout, ct) =>
            RunBoundedAsync(processes, clock, executable, args, workingDirectory, environment, timeout, ct),
        getRoslynEngine: () => services.GetService<IDevBoxRoslynEngine>()
            ?? throw new InvalidOperationException("Roslyn engine (IDevBoxRoslynEngine) is not registered in this host."),
        aspire: new DevBoxAspireHooks(
            aspireSupervisor.StartAsync,
            aspireSupervisor.StopAsync,
            aspireSupervisor.GetResources,
            aspireSupervisor.GetTraces,
            aspireSupervisor.GetLogs),
        clock: clock,
        logger: logger);

    public Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct = default)
        => _core.ExecuteAsync(request, ct);

    private static async Task<HostProcessResult> RunBoundedAsync(
        IProcessRunner processes, TimeProvider clock, string executable, string[] args, string workingDirectory,
        IReadOnlyDictionary<string, string>? environment, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        try
        {
            return await processes.RunAsync(executable, args, workingDirectory, environment, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Command '{executable}' exceeded {(int)timeout.TotalSeconds}s timeout.", ex);
        }
    }
}
