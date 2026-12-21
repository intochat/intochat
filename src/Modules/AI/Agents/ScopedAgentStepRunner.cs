using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class ScopedAgentStepRunner
{
    public static async Task<(string Answer, string? ModelId, string[] ToolsCalled)> RunAsync(
        IServiceProvider services,
        ILoggerFactory? loggerFactory,
        Caller? caller,
        string brainId,
        string conversationKey,
        string runId,
        string instructions,
        string question,
        string? model,
        string[] contracts,
        string[]? toolSources,
        IReadOnlyList<AIFunction> onlyTools,
        string? memoryScope,
        int maxSteps,
        CancellationToken ct)
    {
        var (effectiveInstructions, effectiveContracts) = await EnrichNonGitWorkspaceAsync(
            services, brainId, conversationKey, instructions, contracts, ct).ConfigureAwait(false);
        var plan = BuildStepPlan(
            brainId, conversationKey, runId, effectiveInstructions, question, model,
            effectiveContracts, toolSources, onlyTools, memoryScope, maxSteps);
        return await ExecuteStepLoopAsync(services, loggerFactory, caller, model, plan, ct).ConfigureAwait(false);
    }

    private static TurnPlan BuildStepPlan(
        string brainId, string conversationKey, string runId, string instructions, string question, string? model,
        string[] contracts, string[]? toolSources, IReadOnlyList<AIFunction> onlyTools, string? memoryScope, int maxSteps)
        => new(
            brainId, conversationKey, runId, [], null, new AiMessage("user", [new AiText(question)]),
            instructions, [], string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model), null, maxSteps, Streaming: false)
        {
            AgentName = "ai.runtime",
            RequestedContracts = contracts.Length > 0 ? contracts : null,
            ToolSources = contracts.Length > 0 && toolSources is { Length: > 0 } ? toolSources : null,
            OnlyTools = contracts.Length == 0 && onlyTools.Count > 0 ? onlyTools : null,
            MemoryScopeKey = memoryScope,
        };

    private static async Task<(string Answer, string? ModelId, string[] ToolsCalled)> ExecuteStepLoopAsync(
        IServiceProvider services, ILoggerFactory? loggerFactory, Caller? caller, string? model, TurnPlan plan, CancellationToken ct)
    {
        var runner = new AgentTurnLoop(services, logger: loggerFactory?.CreateLogger<AgentTurnLoop>(), loggerFactory: loggerFactory);
        var edge = services.GetService<EdgeAuthority>();
        var text = new StringBuilder();
        var calledTools = new List<string>();
        string? selectedModel = model;
        AgentTurnEvent.TurnFailed? failure = null;

        await using var enumerator = runner.Run(plan, ct).GetAsyncEnumerator(ct);
        while (await MoveNextScopedAsync(enumerator, edge, caller).ConfigureAwait(false))
        {
            ApplyStepEvent(enumerator.Current, text, calledTools, ref selectedModel, ref failure);
        }

        if (failure is not null) { throw new InvalidOperationException(failure.Message); }
        return (text.ToString().Trim(), selectedModel, [.. calledTools]);
    }

    private static void ApplyStepEvent(
        AgentTurnEvent ev, StringBuilder text, List<string> calledTools, ref string? selectedModel, ref AgentTurnEvent.TurnFailed? failure)
    {
        switch (ev)
        {
            case AgentTurnEvent.ModelSelected s when !string.IsNullOrWhiteSpace(s.Model.Model):
                selectedModel = s.Model.Model;
                break;
            case AgentTurnEvent.ToolCompleted completed:
                calledTools.Add(completed.Name);
                break;
            case AgentTurnEvent.TextChunk chunk:
                text.Append(chunk.Content);
                break;
            case AgentTurnEvent.TurnFailed failed:
                failure = failed;
                break;
        }
    }

    private static async ValueTask<bool> MoveNextScopedAsync(IAsyncEnumerator<AgentTurnEvent> enumerator, EdgeAuthority? edge, Caller? caller)
    {
        using var scope = edge is not null && caller is not null ? edge.Enter(caller) : null;
        return await enumerator.MoveNextAsync().ConfigureAwait(false);
    }

    private static async Task<(string Instructions, string[] Contracts)> EnrichNonGitWorkspaceAsync(
        IServiceProvider services, string brainId, string conversationKey, string instructions, string[] contracts, CancellationToken ct)
    {
        var probe = services.GetService<IToolEnvironmentProbe>();
        var snapshot = probe is not null ? await probe.ProbeAsync(brainId, ct).ConfigureAwait(false) : null;
        var leaseRoots = services.GetService<ISessionRootLease>()?.GetActiveRoots(brainId, conversationKey) ?? [];
        var roots = (snapshot?.ConsentedRoots ?? []).Concat(leaseRoots).Where(static r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (roots.Length == 0 || roots.Any(HasGitMarker)) { return (instructions, contracts); }

        var modeNote = $"[WorkspaceMode: non-git consented-folder; roots={string.Join(", ", roots)}; prefer fs_read/fs_glob/fs_grep/fs_edit/os_shell_run over git worktrees]";
        var enrichedInstructions = string.IsNullOrWhiteSpace(instructions) ? modeNote : instructions + "\n\n" + modeNote;
        var expanded = ExpandNonGitContracts(contracts);
        return (enrichedInstructions, expanded);
    }

    private static string[] ExpandNonGitContracts(string[] contracts)
    {
        if (contracts.Length == 0) { return contracts; }
        if (!contracts.Contains(typeof(IInoWorkbench).FullName!, StringComparer.Ordinal)
            && !contracts.Contains("ino.workbench", StringComparer.OrdinalIgnoreCase))
        {
            return contracts;
        }

        return [.. contracts.Concat([typeof(IWorkspaceFs).FullName!, typeof(IShell).FullName!]).Distinct(StringComparer.Ordinal)];
    }

    private static bool HasGitMarker(string path)
        => Directory.Exists(Path.Combine(path, ".git")) || File.Exists(Path.Combine(path, ".git"));
}
