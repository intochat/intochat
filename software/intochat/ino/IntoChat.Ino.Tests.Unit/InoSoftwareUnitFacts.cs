using DigitalBrain;
using IntoChat.Ino;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Settings;
using IntoChat.Software;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Ino.Tests.Unit;

public sealed class InoSoftwareUnitFacts
{
    [Fact]
    public void InoAssemblyHasZeroForbiddenImplReferences()
    {
        var referencedNames = typeof(InoSoftware).Assembly
            .GetReferencedAssemblies()
            .Select(static a => a.Name)
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .ToArray();

        Assert.DoesNotContain(referencedNames, static n => n!.Contains("Npgsql", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => n!.Contains("Ambystech.Relate", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => n!.Contains("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.OS", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.Software", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.Chat", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.Memory", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.Knowledge", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.ShellApps", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.Data", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void InoSoftwareDualOptionsBindingPrefersPrimaryOverLegacyAiKey()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["IntoChatOS:Modules:ai:Options:MaxConcurrentRequests"] = "16",
                ["IntoChatOS:Modules:ai:Options:MaxOutputTokens"] = "4096",
                ["IntoChatOS:Software:intochat:ino:MaxConcurrentRequests"] = "64",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<InoSoftware, InoOptions, InoOptionsValidator>(config);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<InoOptions>>().Value;
        Assert.Equal(64, options.MaxConcurrentRequests);
        Assert.Equal(4096, options.MaxOutputTokens);
        Assert.Equal("ai", InoSoftware.LegacyModuleKey);
    }

    [Fact]
    public async Task InoSoftwareBootsInMemoryHarnessAndExecutesSystemOneFastPathTurn()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<InoSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.InMemory, harness.Mode);
        Assert.Equal(new SoftwareId("intochat", "ino"), InoSoftware.Descriptor.Id);
        Assert.Equal(typeof(IAgentAsk).Assembly, InoSoftware.Descriptor.ContractsAssembly);

        var settings = harness.Services.GetServices<ISettingsContributor>().ToArray();
        Assert.Contains(settings, static s => s.DescribeSettings().Owner == InoSoftware.PackageId);

        var pipeline = harness.Services.GetRequiredService<ResonanceTurnPipeline>();
        var innerClient = new StubChatClient("system-2-fallback");
        var turn = await pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: harness.Brain.Id.Value,
                Prompt: "What coffee does Alice prefer?",
                RequiredCapabilities: ["skill.coffee", "skill.missing"],
                ResonanceField: new StubResonanceField(
                    new ExpertiseTurnPack(
                        HitSystemOne: true,
                        WinningRuleId: "zettel:coffee",
                        GroundedReplyText: "Alice prefers oat cortado.",
                        PlannedCalls: [],
                        ExpertiseInstructionsBlock: "Alice prefers oat cortado.",
                        PreferredTools: ["zettel:coffee"],
                        ElapsedMilliseconds: 1.2)),
                ChatClient: innerClient),
            ct);

        Assert.True(turn.Receipt.UsedSystemOneFastPath);
        Assert.Equal("system-1-fast-path", turn.Receipt.ExecutionPath);
        Assert.Equal("Alice prefers oat cortado.", turn.ReplyText);
        Assert.Equal("gi-system1:zettel:coffee", turn.ModelId);
        Assert.Equal(0, innerClient.CallCount);
        Assert.True(turn.Advisory.HasGap);
        Assert.Contains("skill.missing", turn.Advisory.MissingCapabilities);
    }

    [Fact]
    public async Task SystemOneFastPathDelegatesToSystemTwoWhenConfidenceIsLow()
    {
        var ct = TestContext.Current.CancellationToken;
        var pipeline = new ResonanceTurnPipeline(
            new CognitiveTurnPreflight(),
            new CapabilityGapAdvisor(),
            Options.Create(new InoOptions { SystemOneConfidenceThreshold = 0.90 }));

        var innerClient = new StubChatClient("system-2-answer");
        var turn = await pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: "alice",
                Prompt: "Explain quantum chromodynamics",
                ResonanceField: new StubResonanceField(
                    new ExpertiseTurnPack(
                        HitSystemOne: false,
                        WinningRuleId: null,
                        GroundedReplyText: null,
                        PlannedCalls: [],
                        ExpertiseInstructionsBlock: "Weak match",
                        PreferredTools: [],
                        ElapsedMilliseconds: 2.0)),
                ChatClient: innerClient),
            ct);

        Assert.False(turn.Receipt.UsedSystemOneFastPath);
        Assert.Equal("system-2-assisted", turn.Receipt.ExecutionPath);
        Assert.Equal("system-2-answer", turn.ReplyText);
        Assert.Equal(1, innerClient.CallCount);
    }

    private sealed class StubChatClient(string reply) : IChatClient
    {
        public int CallCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply))
            {
                ModelId = "stub-system-2",
            });
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            CallCount++;
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubResonanceField(ExpertiseTurnPack pack) : IResonanceField
    {
        public Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default)
            => Task.FromResult(new ResonanceFieldGateOutcome());
        public Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic = null, int maxFiles = 256, bool useTeacherModel = true, CancellationToken ct = default)
            => Task.FromResult(new GiSourceIngestionOutcome());
        public Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default)
            => Task.FromResult(new GiReadinessSnapshot());
        public Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default)
            => Task.FromResult(new GiReadinessSnapshot());
        public Task<int> SyncMountedSkills(CancellationToken ct = default) => Task.FromResult(0);
        public Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default)
            => Task.FromResult(new ResonanceSkillSynthesisOutcome());
        public Task<string> Observe(KnotObservation observation, CancellationToken ct = default) => Task.FromResult(observation.PrimaryKnotId);
        public Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default) => Task.FromResult(0);
        public Task<ExpertiseTurnPack> PrepareTurn(string utterance, string conversationKey = "conversations/main", string modality = "chat", string[]? extraCasSeeds = null, CancellationToken ct = default)
            => Task.FromResult(pack);
        public Task RecordEpisode(string runId, string utterance, string replyText, ResonanceEpisodeToolCall[] toolCalls, string modality = "chat", string conversationKey = "conversations/main", CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<GiProjectXRayOutcome> StartProjectXRay(string rootPath, string? projectGoal = null, int maxFiles = 512, bool queueTeacherDistillation = true, CancellationToken ct = default)
            => Task.FromResult(new GiProjectXRayOutcome());
        public Task<GiExportedExpertisePack> ExportExperienceExpertise(string? experienceNamespace = null, float minRuleConfidence = 0.7f, CancellationToken ct = default)
            => Task.FromResult(new GiExportedExpertisePack());
        public Task<int> ImportExperienceExpertise(GiExportedExpertisePack pack, string? targetNamespace = null, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task<PortableKnowledgeGraph> ExportKnowledgeGraph(string packId, string? domainPrefix = null, float minConfidence = 0.7f, CancellationToken ct = default)
            => Task.FromResult(new PortableKnowledgeGraph());
        public Task<int> ImportKnowledgeGraph(PortableKnowledgeGraph pack, bool mountVerifiedScripts = true, CancellationToken ct = default)
            => Task.FromResult(0);
    }
}
