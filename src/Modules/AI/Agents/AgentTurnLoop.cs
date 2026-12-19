using IntoChat.OS.Modules.AI.Agents.Context;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class AgentTurnLoop(
    IServiceProvider services,
    Func<string, CancellationToken, Task<ContextSnapshot>>? readContext = null,
    Func<string, CancellationToken, Task<IReadOnlyList<string>>>? readOpenApps = null,
    ILogger<AgentTurnLoop>? logger = null,
    ILoggerFactory? loggerFactory = null)
{
    private readonly ILogger<AgentTurnLoop>? _logger = logger;
    private readonly AgentTurnRunner _runner = new(services, readContext, readOpenApps, loggerFactory?.CreateLogger<AgentTurnRunner>(), loggerFactory);

    public bool SensitiveTelemetry { get => _runner.SensitiveTelemetry; set => _runner.SensitiveTelemetry = value; }

    public static bool IsTrustedInterrupt(ContextEntry entry) => AgentTurnRunner.IsTrustedInterrupt(entry);

    public static string AgentName(string conversation) => AgentTurnRunner.AgentName(conversation);

    public IAsyncEnumerable<AgentTurnEvent> Run(TurnPlan plan, CancellationToken ct = default) => _runner.Run(plan, ct);
}
