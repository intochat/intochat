using System.Text.Json;
using IntoChat.Assistant.Work;
using IntoChat.Modules.AI.Models;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Assistant.Tests.Unit;

public sealed class Wave7OrchestrationAndEgmFacts
{
    [Fact]
    public void EgmHarnessEvaluatesAllSevenLensesDeterministically()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);
        var harness = new EgmHarness(new FixedTimeProvider(fixedNow));

        var run = new OrchestrationRunDto(
            RunId: "work-001",
            Goal: "Implement unified durable orchestration and 7-lens EGM review",
            Phase: OrchestrationPhases.Running,
            DelegationTier: DelegationTiers.BackgroundTask,
            ParentRunId: null,
            Summary: "Two of three steps completed cleanly.",
            CreatedAtUtc: fixedNow.AddMinutes(-5),
            UpdatedAtUtc: fixedNow,
            Steps:
            [
                new OrchestrationStepDto(0, "Define contracts", OrchestrationPhases.Completed, "Contracts written", fixedNow.AddMinutes(-3)),
                new OrchestrationStepDto(1, "Implement grains", OrchestrationPhases.Completed, "Grains written", fixedNow.AddMinutes(-1)),
                new OrchestrationStepDto(2, "Verify tests", OrchestrationPhases.Running, null, fixedNow),
            ]);

        var report = harness.Evaluate(run);

        Assert.Equal("work-001", report.RunId);
        Assert.Equal(fixedNow, report.EvaluatedAtUtc);
        Assert.Equal(7, report.Lenses.Length);
        Assert.True(report.Passed);
        Assert.InRange(report.OverallScore, EgmHarness.PassThreshold, 100);
        Assert.Contains(report.Lenses, static l => l.Lens == "clarity");
        Assert.Contains(report.Lenses, static l => l.Lens == "decomposition");
        Assert.Contains(report.Lenses, static l => l.Lens == "delegation");
        Assert.Contains(report.Lenses, static l => l.Lens == "progress");
        Assert.Contains(report.Lenses, static l => l.Lens == "determinism");
        Assert.Contains(report.Lenses, static l => l.Lens == "observability");
        Assert.Contains(report.Lenses, static l => l.Lens == "safety");
    }

    [Fact]
    public void EgmHarnessFlagsFailedUnexplainedRun()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 25, 9, 30, 0, TimeSpan.Zero);
        var harness = new EgmHarness(new FixedTimeProvider(fixedNow));

        var run = new OrchestrationRunDto(
            RunId: "",
            Goal: "",
            Phase: OrchestrationPhases.Failed,
            DelegationTier: 99,
            ParentRunId: null,
            Summary: null,
            CreatedAtUtc: fixedNow,
            UpdatedAtUtc: fixedNow.AddMinutes(-1),
            Steps: []);

        var report = harness.Evaluate(run);

        Assert.False(report.Passed);
        Assert.True(report.OverallScore < EgmHarness.PassThreshold);
        Assert.Contains(report.Lenses, static l => l.Lens == "safety" && l.Verdict == "fail");
    }

    [Fact]
    public void DelegationTiersAndPhasesClampAndClassifyCorrectly()
    {
        Assert.Equal(DelegationTiers.Subagent, DelegationTiers.Clamp(0));
        Assert.Equal(DelegationTiers.BackgroundTask, DelegationTiers.Clamp(2));
        Assert.Equal(DelegationTiers.Worker, DelegationTiers.Clamp(9));

        Assert.Equal("subagent", DelegationTiers.Name(1));
        Assert.Equal("background-task", DelegationTiers.Name(2));
        Assert.Equal("worker", DelegationTiers.Name(3));

        Assert.False(OrchestrationPhases.IsTerminal(OrchestrationPhases.Queued));
        Assert.False(OrchestrationPhases.IsTerminal(OrchestrationPhases.Running));
        Assert.False(OrchestrationPhases.IsTerminal(OrchestrationPhases.Paused));
        Assert.True(OrchestrationPhases.IsTerminal(OrchestrationPhases.Completed));
        Assert.True(OrchestrationPhases.IsTerminal(OrchestrationPhases.Failed));
        Assert.True(OrchestrationPhases.IsTerminal(OrchestrationPhases.Cancelled));
    }

    [Fact]
    public void AiContractsJsonRoundTripsAllWave7OrchestrationDtos()
    {
        var now = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        var spawn = new OrchestrationSpawnRequest("Ship Wave 7", DelegationTiers.Worker, "parent-1", "gpt-5", ["mcp"], ["step-1"], true);
        var steer = new OrchestrationSteerRequest("reprioritize", "promote to worker", DelegationTiers.Worker);
        var review = new EgmReviewReportDto(
            "work-json",
            92,
            true,
            now,
            [new EgmLensScoreDto("clarity", 95, "pass", "Clear goal")],
            "Passed");
        var run = new OrchestrationRunDto(
            "work-json",
            "Ship Wave 7",
            OrchestrationPhases.Running,
            DelegationTiers.Worker,
            "parent-1",
            "Running",
            now,
            now,
            [new OrchestrationStepDto(0, "step-1", OrchestrationPhases.Running, "in progress", now)],
            review);

        var spawnJson = JsonSerializer.Serialize(spawn, AiContractsJson.Default.OrchestrationSpawnRequest);
        var steerJson = JsonSerializer.Serialize(steer, AiContractsJson.Default.OrchestrationSteerRequest);
        var runsJson = JsonSerializer.Serialize([run], AiContractsJson.Default.OrchestrationRunDtoArray);

        Assert.Equal(spawn.Goal, JsonSerializer.Deserialize(spawnJson, AiContractsJson.Default.OrchestrationSpawnRequest)?.Goal);
        Assert.Equal(steer.Action, JsonSerializer.Deserialize(steerJson, AiContractsJson.Default.OrchestrationSteerRequest)?.Action);
        var decodedRuns = JsonSerializer.Deserialize(runsJson, AiContractsJson.Default.OrchestrationRunDtoArray);
        Assert.NotNull(decodedRuns);
        Assert.Single(decodedRuns);
        Assert.Equal(92, decodedRuns[0].EgmReview?.OverallScore);
    }

    [Fact]
    public async Task AssistantSoftwareRegistersOrchestratorWorkNeuronsAndEgmHarness()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Contains(typeof(Assistant), AssistantSoftware.Descriptor.NeuronTypes);
        Assert.Contains(typeof(Work.Orchestrator), AssistantSoftware.Descriptor.NeuronTypes);
        Assert.Contains(typeof(Work.Work), AssistantSoftware.Descriptor.NeuronTypes);

        await using var harness = await SoftwareTestHarness<AssistantSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        var egm = harness.Services.GetRequiredService<EgmHarness>();
        Assert.NotNull(egm);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
