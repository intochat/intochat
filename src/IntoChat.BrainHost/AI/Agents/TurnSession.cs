using IntoChat.Access;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.AI.Inference;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Agents;

internal sealed class TurnSession(
    TurnPlan effectivePlan,
    ResolvedModel resolved,
    ModelDescriptor descriptor,
    TurnCompactionBudget budget,
    ChatOptions initialOptions,
    IReadOnlyList<ChatMessage> knowledgeMessages,
    ActiveToolSurface toolSurface,
    List<AITool> additionalTools,
    CallerAuthority? edge,
    bool sensitiveTelemetry,
    Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync,
    Action<AgentTurnEvent> tryEmit,
    ILogger logger,
    IServiceProvider? services) : IDisposable
{
    private readonly SemaphoreSlim _writeToolGate = new(1, 1);

    public TurnPlan EffectivePlan { get; } = effectivePlan;
    public ResolvedModel Resolved { get; set; } = resolved;
    public ModelDescriptor Descriptor { get; set; } = descriptor;
    public TurnCompactionBudget Budget { get; set; } = budget;
    public ChatOptions InitialOptions { get; } = initialOptions;
    public IReadOnlyList<ChatMessage> KnowledgeMessages { get; } = knowledgeMessages;
    public ActiveToolSurface ToolSurface { get; } = toolSurface;
    public List<AITool> AdditionalTools { get; } = additionalTools;
    public CallerAuthority? Edge { get; } = edge;
    public bool SensitiveTelemetry { get; } = sensitiveTelemetry;
    public Func<AgentTurnEvent, CancellationToken, Task> EmitAckAsync { get; } = emitAckAsync;
    public Action<AgentTurnEvent> TryEmit { get; } = tryEmit;
    public ILogger Logger { get; } = logger;
    public IServiceProvider? Services { get; } = services;

    public async ValueTask<T> ExecuteWithConcurrencyPolicyAsync<T>(
        bool isReadOnly,
        Func<CancellationToken, ValueTask<T>> action,
        CancellationToken ct)
    {
        if (isReadOnly)
        {
            return await action(ct).ConfigureAwait(false);
        }

        await _writeToolGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await action(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeToolGate.Release();
        }
    }

    public void RecalculateBudget(string? instructions = null)
        => Budget = TurnCompactionFactory.CalculateBudget(
            Resolved,
            Descriptor,
            instructions ?? InitialOptions.Instructions,
            ToolSurface.ActiveTools,
            KnowledgeMessages);

    public void Dispose() => _writeToolGate.Dispose();
}
