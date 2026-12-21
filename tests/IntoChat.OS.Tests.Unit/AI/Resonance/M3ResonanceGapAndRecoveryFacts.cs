using DigitalBrain;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace IntoChat.OS.Tests.Unit.AI.Resonance;

public sealed class M3ResonanceGapAndRecoveryFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PreflightMemoization_CachesOncePerTurnAndInvalidatesCleanly()
    {
        var memo = new PreflightMemoization();
        Assert.False(memo.TryGetMemoizedTurn(out _));
        Assert.Equal(0, memo.ExecutionCount);

        var turn = new ResonanceTurnContext(new BrainId("b-memo"), "r-1", "conv/1", "inspect binary.exe");
        var perception = new EntityPerceptionService();
        var first = await CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn, perception, "inspect binary.exe", "chat", Ct);
        var second = await CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn, perception, "inspect binary.exe", "chat", Ct);

        Assert.Same(first, second);
        Assert.Equal(1, memo.ExecutionCount);
        Assert.True(memo.TryGetMemoizedTurn(out var hit));
        Assert.Same(first, hit);

        memo.Invalidate();
        Assert.False(memo.TryGetMemoizedTurn(out _));
        _ = await CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn, perception, "inspect binary.exe", "chat", Ct);
        Assert.Equal(2, memo.ExecutionCount);
    }

    [Theory]
    [InlineData("Inspect mycliagent.exe")]
    [InlineData("Analyze WinFormsCalc.dll")]
    [InlineData("Disassemble and decompile this binary")]
    [InlineData("Run powershell cli grep and glob")]
    public void GiPreflightService_DetectsExpandedEngineeringTokens(string prompt)
        => Assert.True(GiPreflightService.HasEngineeringIntent(prompt));

    [Fact]
    public void ReflexExecutionPipeline_RecognizesSafeReadOnlySystemOneProbes()
    {
        Assert.True(ReflexExecutionPipeline.IsSafeSystemOneProbeTool("os_shell_which"));
        Assert.True(ReflexExecutionPipeline.IsSafeSystemOneProbeTool("os_which"));
        Assert.True(ReflexExecutionPipeline.IsSafeSystemOneProbeTool("fs_glob"));
        Assert.True(ReflexExecutionPipeline.IsSafeSystemOneProbeTool("windows_roots"));
        Assert.False(ReflexExecutionPipeline.IsSafeSystemOneProbeTool("fs_write"));
        Assert.False(ReflexExecutionPipeline.IsSafeSystemOneProbeTool("os_shell_run"));
    }

    [Fact]
    public async Task CapabilityGapAdvisor_ProposesMatchingSkillWithoutAutoInstall()
    {
        var skill = new SkillManifest("skill/remove-bg", "intochat", "1.0.0", "Remove Background", "Remove image background from png", "wand", "Creative", ["entity.canvas.raster"], 0, 1, 1, 1, 1, 1024, "sha-bg", DateTimeOffset.UtcNow);
        var marketplace = new StubMarketplace([skill], []);
        var services = new ServiceCollection().AddSingleton<IMarketplace>(marketplace).BuildServiceProvider();
        var advisor = new CapabilityGapAdvisor(new FakeTimeProvider());

        var proposal = await advisor.DetectGapsAsync(new BrainId("b-gap"), "Remove background from photo.png", decisionGateAbstained: true, [], null, services, Ct);

        Assert.NotNull(proposal);
        Assert.Equal("skill", proposal!.Kind);
        Assert.Equal("skill/remove-bg", proposal.Id);
        Assert.True(proposal.RequiresPersonConsent);
        Assert.Equal(0, marketplace.UpsertCount);
        Assert.Contains("requiresPersonConsent=true", CapabilityGapAdvisor.FormatProposalInstruction(proposal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CapabilityGapAdvisor_ReturnsNullWhenAbstainFalseAndNoUnhandledExtension()
    {
        var skill = new SkillManifest("skill/remove-bg", "intochat", "1.0.0", "Remove Background", "Remove image background", "wand", "Creative", [], 0, 1, 1, 1, 1, 1024, "sha-bg", DateTimeOffset.UtcNow);
        var services = new ServiceCollection().AddSingleton<IMarketplace>(new StubMarketplace([skill], [])).BuildServiceProvider();
        var advisor = new CapabilityGapAdvisor(new FakeTimeProvider());

        var proposal = await advisor.DetectGapsAsync(new BrainId("b-gap"), "hello world", decisionGateAbstained: false, ["skill/existing"], null, services, Ct);

        Assert.Null(proposal);
    }

    [Fact]
    public async Task BrainResonanceCoordinator_RecordsToolFailureSubstitutionAndDetectsTraceRecovery()
    {
        var traces = new List<(string ToolName, string ArgumentsJson, string ResultJson)>
        {
            ("os_shell_run", """{"command":"objdump -d app.exe"}""", """{"exitCode":1,"standardError":"'objdump' is not recognized"}"""),
            ("os_shell_run", """{"command":"Airesoft.DisAsm app.exe"}""", """{"exitCode":0,"standardOutput":"Main()"}"""),
        };

        var recoveries = ResonanceContextReceiptHelper.DetectToolFailureRecoveries(traces);
        var rec = Assert.Single(recoveries);
        Assert.Equal(("missing_executable", "objdump", "Airesoft.DisAsm"), rec);

        var coordinator = new BrainResonanceCoordinator();
        var brain = new BrainId("b-rec");
        await coordinator.RecordToolFailureRecoveryAsync(brain, "run-1", rec.FailureClass, rec.FailedTarget, rec.ReplacementTarget, "disassemble app.exe", Ct);
        var zettels = coordinator.GetRegisteredZettels(brain);
        Assert.Contains(zettels, static z => z.KnotId == "tool:Airesoft.DisAsm" && z.TiedKnotIds.Contains("tool:objdump"));
    }

    [Fact]
    public async Task CognitiveTurnPreflight_SeedsToolTagsFromEnvironmentProbe()
    {
        var probe = new StubEnvProbe(new ToolEnvironmentSnapshot("Windows 11", "X64", "pwsh", [@"E:\proj"], [new DetectedCliTool("Airesoft.DisAsm", @"C:\tools\Airesoft.DisAsm.exe")], DateTimeOffset.UtcNow));
        var services = new ServiceCollection().AddSingleton<IToolEnvironmentProbe>(probe).BuildServiceProvider();
        var turn = new ResonanceTurnContext(new BrainId("b-env"), "r-env", "conv/env", "disassemble app.exe", ScopedServices: services);

        var prepared = await CognitiveTurnPreflight.PrepareAsync(turn, new EntityPerceptionService(), "disassemble app.exe", "chat", Ct);

        Assert.Contains("tool:Airesoft.DisAsm", prepared.StoredEntityIds);
    }

    [Fact]
    public async Task CapabilityGapAdvisor_FiltersInstalledCandidatesBeyondFirstSixteen()
    {
        var skills = Enumerable.Range(0, 20)
            .Select(i => new SkillManifest($"acme/xlsx-helper-{i:00}", "acme", "1.0.0", $"Xlsx Helper {i:00}", "Excel xlsx parser", "table", "Tools", ["xlsx"], 0, 1, 1, 1, 1, 1024, $"sha-{i}", DateTimeOffset.UtcNow))
            .ToArray();
        var services = new ServiceCollection()
            .AddSingleton<IMarketplace>(new StubMarketplace(skills, []))
            .AddSingleton<ICapabilitySatisfaction>(new StubSatisfaction(skills[..19].Select(static s => s.SkillId)))
            .BuildServiceProvider();
        var advisor = new CapabilityGapAdvisor(new FakeTimeProvider());

        var proposal = await advisor.DetectGapsAsync(new BrainId("b-gap20"), "open book.xlsx", true, [], null, services, Ct);

        Assert.NotNull(proposal);
        Assert.Equal("acme/xlsx-helper-19", proposal!.Id);
    }

    private sealed class StubSatisfaction(IEnumerable<string> installed) : ICapabilitySatisfaction
    {
        private readonly HashSet<string> _installed = new(installed, StringComparer.OrdinalIgnoreCase);
        public Task<bool> Satisfied(string brainId, string capabilityId, CancellationToken ct = default)
            => Task.FromResult(_installed.Contains(capabilityId));
    }

    private sealed class StubEnvProbe(ToolEnvironmentSnapshot snapshot) : IToolEnvironmentProbe
    {
        public Task<ToolEnvironmentSnapshot> ProbeAsync(string brainId, CancellationToken cancellationToken = default) => Task.FromResult(snapshot);
        public void InvalidateCache(string? brainId = null) { }
    }

    private sealed class StubMarketplace(SkillManifest[] skills, MarketplaceListing[] apps) : IMarketplace
    {
        public int UpsertCount { get; private set; }
        public Task<MarketplaceListing[]> List() => Task.FromResult(apps);
        public Task<MarketplaceListing?> Read(string publisher, string name) => Task.FromResult<MarketplaceListing?>(null);
        public Task Upsert(MarketplaceListing listing) { UpsertCount++; return Task.CompletedTask; }
        public Task Remove(string publisher, string name) => Task.CompletedTask;
        public Task<ExperienceManifest[]> ListExperiences() => Task.FromResult<ExperienceManifest[]>([]);
        public Task<ExperienceBundle?> ReadExperience(string experienceId) => Task.FromResult<ExperienceBundle?>(null);
        public Task UpsertExperience(ExperienceBundle bundle) { UpsertCount++; return Task.CompletedTask; }
        public Task RemoveExperience(string experienceId) => Task.CompletedTask;
        public Task<SkillManifest[]> ListSkills() => Task.FromResult(skills);
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => Task.FromResult<PublicProfileMetadata?>(null);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => Task.FromResult<PublicProfileMetadata[]>([]);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) { UpsertCount++; return Task.CompletedTask; }
    }
}
