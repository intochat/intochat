using System.Threading.Channels;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Work;
using IntoChat.Software.Assistant.Internal.Activity;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Assistant.Internal.Work;

internal sealed record OrchestrationWorkItem(BrainId Brain, OrchestrationRunDto Run, OrchestrationSpawnRequest Request);

internal sealed class OrchestrationExecutionQueue
{
    private readonly Channel<OrchestrationWorkItem> _channel = Channel.CreateBounded<OrchestrationWorkItem>(
        new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.Wait });

    public ChannelWriter<OrchestrationWorkItem> Writer => _channel.Writer;
    public ChannelReader<OrchestrationWorkItem> Reader => _channel.Reader;
}

internal sealed class OrchestrationExecutionWorker(
    OrchestrationExecutionQueue queue,
    INeuronProxies neuronProxies,
    ActivityEventBroker activityBroker,
    TimeProvider clock,
    ILogger<OrchestrationExecutionWorker>? logger = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
        {
            _ = Task.Run(() => ExecuteRunAsync(item, stoppingToken), CancellationToken.None);
        }
    }

    private async Task ExecuteRunAsync(OrchestrationWorkItem item, CancellationToken ct)
    {
        using var scope = OrleansCallerAmbient.Instance.Enter(Caller.OfKernel(item.Brain));
        var run = item.Run;
        var runGrain = neuronProxies.Get<IOrchestrationRun>(new NeuronId(item.Brain, "ai.orchestration-run", run.RunId));
        var orch = neuronProxies.Get<IOrchestrator>(new NeuronId(item.Brain, "ai.orchestrator", "index"));

        try
        {
            var steps = run.Steps.Length > 0
                ? run.Steps.ToArray()
                : [new OrchestrationStepDto(0, run.Goal, OrchestrationPhases.Queued, UpdatedAtUtc: clock.GetUtcNow())];

            var lastAnswer = string.Empty;
            for (var i = 0; i < steps.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var latest = await runGrain.ReadAsync(ct);
                if (latest is not null && OrchestrationPhases.IsTerminal(latest.Phase))
                {
                    return;
                }

                steps[i] = steps[i] with { Phase = OrchestrationPhases.Running, UpdatedAtUtc = clock.GetUtcNow() };
                run = run with { Steps = [.. steps], UpdatedAtUtc = clock.GetUtcNow() };
                await CheckpointAndBroadcastAsync(item.Brain, runGrain, orch, run, ct);

                var askKey = $"orch:{run.RunId}:step:{i}";
                var ask = neuronProxies.Get<IAgentAsk>(new NeuronId(item.Brain, "ai.ask", askKey));
                var prompt = steps.Length == 1
                    ? run.Goal
                    : $"Goal: {run.Goal}\nStep {i + 1}/{steps.Length}: {steps[i].Title}";
                var res = await ask.AskAgent(
                    new AgentAskRequest(
                        Prompt: prompt,
                        SpecialistHandle: item.Request.AgentHandle,
                        ToolSources: item.Request.ToolSources,
                        Model: item.Request.Model),
                    ct);
                lastAnswer = res.Answer;

                steps[i] = steps[i] with { Phase = OrchestrationPhases.Completed, Output = lastAnswer, UpdatedAtUtc = clock.GetUtcNow() };
                run = run with { Steps = [.. steps], Summary = lastAnswer, UpdatedAtUtc = clock.GetUtcNow() };
                await CheckpointAndBroadcastAsync(item.Brain, runGrain, orch, run, ct);
            }

            run = run with { Phase = OrchestrationPhases.Completed, Summary = lastAnswer, UpdatedAtUtc = clock.GetUtcNow() };
            await CheckpointAndBroadcastAsync(item.Brain, runGrain, orch, run, ct);
            await NotifyOwnerAsync(item.Brain, $"Completed: {run.Goal}", string.IsNullOrWhiteSpace(lastAnswer) ? "Workflow finished." : lastAnswer, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Orchestration run '{RunId}' failed.", run.RunId);
            run = run with { Phase = OrchestrationPhases.Failed, Summary = ex.Message, UpdatedAtUtc = clock.GetUtcNow() };
            await CheckpointAndBroadcastAsync(item.Brain, runGrain, orch, run, ct);
            await NotifyOwnerAsync(item.Brain, $"Failed: {run.Goal}", ex.Message, ct);
        }
    }

    private async Task CheckpointAndBroadcastAsync(
        BrainId brain,
        IOrchestrationRun runGrain,
        IOrchestrator orch,
        OrchestrationRunDto run,
        CancellationToken ct)
    {
        _ = await runGrain.CheckpointAsync(run, ct: ct);
        await orch.ReportState(run, ct);

        double? progress = run.Steps.Length > 0
            ? run.Steps.Count(static s => string.Equals(s.Phase, OrchestrationPhases.Completed, StringComparison.OrdinalIgnoreCase)) / (double)run.Steps.Length
            : null;

        activityBroker.Publish(
            brain.Value,
            new ActivityEventDto(
                "orchestration",
                Item: new ActivityRunningItemDto(
                    Kind: "orchestration",
                    Id: run.RunId,
                    Title: run.Goal,
                    Phase: run.Phase,
                    Progress: progress,
                    Detail: run.Summary ?? $"Steps: {run.Steps.Length}",
                    CanPause: string.Equals(run.Phase, OrchestrationPhases.Running, StringComparison.OrdinalIgnoreCase),
                    CanResume: string.Equals(run.Phase, OrchestrationPhases.Paused, StringComparison.OrdinalIgnoreCase),
                    CanCancel: !OrchestrationPhases.IsTerminal(run.Phase))));
    }

    private async Task NotifyOwnerAsync(BrainId brain, string title, string body, CancellationToken ct)
    {
        try
        {
            var inbox = neuronProxies.Get<INotificationsInbox>(INotificationsInbox.Key(brain.Value));
            _ = await inbox.NotifyAsync(title, body, NotificationPriority.Normal, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }
}
