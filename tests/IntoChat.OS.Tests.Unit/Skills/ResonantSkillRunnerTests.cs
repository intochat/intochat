using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Core.Contexts.AI.Skills;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Skills;

public sealed class ResonantSkillRunnerTests
{
    [Fact]
    public void SkillRebaseEngine_Resolve_PreservesPrivateDefault_AppliesPatch_AndAutoRebasesOntoV110()
    {
        var patch = new SkillPatch(
            PatchId: "patch-1",
            BaseSkillId: "intochat/lottie-creator",
            Title: "My Lottie Creator",
            ReplaceSteps: [new SkillStep("export", "effectcraft.export_lottie", """{"format":"lottie","fps":60}""")],
            AppendSteps: [new SkillStep("qa", "effectcraft.render_frame", """{"frame":0}""")],
            AddedRules: ["Always export at 60fps.", "Rule-A"]);

        Assert.Equal(SkillVisibility.Private, patch.Visibility);

        var upstreamV100 = new DeclarativeSkill(
            SkillId: "intochat/lottie-creator",
            Version: "1.0.0",
            Title: "Lottie Creator",
            Domain: "creative.lottie",
            Archetypes: ["icon", "loader"],
            DefaultArchetype: "icon",
            Steps:
            [
                new SkillStep("open", "effectcraft.open"),
                new SkillStep("export", "effectcraft.export_lottie", """{"format":"lottie"}"""),
            ],
            Rules: ["Rule-A"]);

        var resolvedV100 = SkillRebaseEngine.Resolve(upstreamV100, patch);
        Assert.Equal("1.0.0+overlay", resolvedV100.Version);
        Assert.Equal("My Lottie Creator", resolvedV100.Title);
        Assert.Equal(3, resolvedV100.Steps.Length);
        Assert.Equal("""{"format":"lottie","fps":60}""", resolvedV100.Steps[1].ArgsJson);
        Assert.Equal("qa", resolvedV100.Steps[2].Id);
        Assert.Equal(["Rule-A", "Always export at 60fps."], resolvedV100.Rules);

        var upstreamV110 = upstreamV100 with
        {
            Version = "1.1.0",
            Steps =
            [
                new SkillStep("open", "effectcraft.open"),
                new SkillStep("new_comp", "effectcraft.new_comp"),
                new SkillStep("export", "effectcraft.export_lottie", """{"format":"lottie"}"""),
            ],
            Rules = ["Rule-A", "Rule-B"],
        };

        var rebasedV110 = SkillRebaseEngine.Resolve(upstreamV110, patch);
        Assert.Equal("1.1.0+overlay", rebasedV110.Version);
        Assert.Equal(["open", "new_comp", "export", "qa"], rebasedV110.Steps.Select(static s => s.Id).ToArray());
        Assert.Equal("""{"format":"lottie","fps":60}""", rebasedV110.Steps[2].ArgsJson);
        Assert.Equal(["Rule-A", "Rule-B", "Always export at 60fps."], rebasedV110.Rules);
    }

    [Fact]
    public async Task ResonantSkillRunner_RunAsync_CallsBeginAdvanceComplete_WhenLottieExportSucceeds()
    {
        var work = new FakeWork();
        var capabilities = new FakeCapabilityRegistry(new Dictionary<string, CapabilityResult>
        {
            ["effectcraft.open"] = new(true, "opened"),
            ["effectcraft.export_lottie"] = new(true, """{"artifact":"badge.lottie"}"""),
        });
        var runner = new ResonantSkillRunner(capabilities, work, [new LottieSkillVerifier()]);
        var skill = CreateLottieSkill(
            new SkillStep("open", "effectcraft.open"),
            new SkillStep("export", "effectcraft.export_lottie"));

        var outcome = await runner.RunAsync(skill, userOverlay: null, brief: "make an icon", CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal("work-1", outcome.WorkId);
        Assert.Equal(["Begin", "Advance:1", "Advance:2", "Advance:3", "Complete"], work.Events);
    }

    [Fact]
    public async Task ResonantSkillRunner_RunAsync_CallsFail_WhenLottieVerifierRejectsMissingLottieOutput()
    {
        var work = new FakeWork();
        var capabilities = new FakeCapabilityRegistry(new Dictionary<string, CapabilityResult>
        {
            ["effectcraft.open"] = new(true, "opened"),
            ["effectcraft.export_lottie"] = new(true, """{"artifact":"preview.png"}"""),
        });
        var runner = new ResonantSkillRunner(capabilities, work, [new LottieSkillVerifier()]);
        var skill = CreateLottieSkill(
            new SkillStep("open", "effectcraft.open"),
            new SkillStep("export", "effectcraft.export_lottie"));

        var outcome = await runner.RunAsync(skill, userOverlay: null, brief: "make an icon", CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Contains(".lottie", outcome.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["Begin", "Advance:1", "Advance:2", "Fail"], work.Events);
    }

    [Fact]
    public async Task ResonantSkillRunner_RunAsync_CallsFail_WhenUnknownCapabilityOpIsInvoked()
    {
        var work = new FakeWork();
        var capabilities = new FakeCapabilityRegistry(new Dictionary<string, CapabilityResult>());
        var runner = new ResonantSkillRunner(capabilities, work, [new LottieSkillVerifier()]);
        var skill = CreateLottieSkill(new SkillStep("bad", "effectcraft.does_not_exist"));

        var outcome = await runner.RunAsync(skill, userOverlay: null, brief: "make an icon", CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Contains("Unknown capability op", outcome.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["Begin", "Fail"], work.Events);
    }

    [Fact]
    public void ShippedSkillCatalog_All_ContainsLottieCreator()
    {
        Assert.Contains(
            ShippedSkillCatalog.All,
            static bundle => string.Equals(bundle.Manifest.SkillId, "intochat/lottie-creator", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(ShippedSkillCatalog.FindById("intochat/lottie-creator"));
    }

    private static DeclarativeSkill CreateLottieSkill(params SkillStep[] steps) => new(
        SkillId: "intochat/lottie-creator",
        Version: "1.0.0",
        Title: "Lottie Creator",
        Domain: "creative.lottie",
        Archetypes: ["icon"],
        DefaultArchetype: "icon",
        Steps: steps,
        Rules: []);

    private sealed class FakeCapabilityRegistry(IReadOnlyDictionary<string, CapabilityResult> results) : ISkillCapabilityRegistry
    {
        public bool HasOp(string op) => results.ContainsKey(op);

        public Task<CapabilityResult> InvokeAsync(string op, string argsJson, CancellationToken ct) =>
            Task.FromResult(results.TryGetValue(op, out var result)
                ? result
                : new CapabilityResult(false, "", $"Unknown capability op '{op}'."));
    }

    private sealed class FakeWork : IWork
    {
        public List<string> Events { get; } = [];

        public Task<WorkSnapshot> Begin(string owner, string key, string title, int total, string conversationKey, CancellationToken ct = default)
        {
            Events.Add("Begin");
            return Task.FromResult(new WorkSnapshot(
                "work-1", owner, key, title, conversationKey, "running", 0, total, 0, null, DateTimeOffset.UtcNow, null));
        }

        public Task Advance(string workId, int done, long cursor, CancellationToken ct = default)
        {
            Events.Add($"Advance:{done}");
            return Task.CompletedTask;
        }

        public Task Complete(string workId, CancellationToken ct = default)
        {
            Events.Add("Complete");
            return Task.CompletedTask;
        }

        public Task Fail(string workId, string error, CancellationToken ct = default)
        {
            Events.Add("Fail");
            return Task.CompletedTask;
        }

        public Task<WorkSnapshot> Block(string workId, WorkBlockReason reason, long resumeCursor = 0, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<WorkSnapshot> Unblock(string workId, string resolutionPayload, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task PublishEvent(string workId, WorkEvent evt, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task<WorkSnapshot> Cancel(string workId, string? reason = null, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<WorkSnapshot?> Inspect(string workId, CancellationToken ct = default) =>
            Task.FromResult<WorkSnapshot?>(null);

        public Task<WorkSnapshot[]> List(CancellationToken ct = default) =>
            Task.FromResult<WorkSnapshot[]>([]);
    }
}
