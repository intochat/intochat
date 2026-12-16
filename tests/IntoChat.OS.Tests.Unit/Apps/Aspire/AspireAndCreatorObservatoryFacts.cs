using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.Aspire;
using IntoChat.Aspire.Screens;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace IntoChat.OS.Tests.Unit.Apps.Aspire;

/// <summary>
/// Sovereign OS Telemetry Observatory verification (#1055) for <see cref="AspireApp"/> and <see cref="CreatorApp"/>:
/// surfaces <see cref="JarvisReadinessScorecard"/>, <c>os-a</c>/<c>os-b</c> replicas + Owner-gated <c>roll-kernel</c>,
/// <c>pin-vault</c> lock/RAM presence, <c>operator_pool</c> active/parked &amp; RAM/CPU gauges, and <c>EvalCertificate</c> export.
/// </summary>
public sealed class AspireAndCreatorObservatoryFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AspireApp_RendersObservatoryTelemetry_And_EnforcesOwnerStandingOnRollKernel()
    {
        using var vault = new PinnedSecretReceiverVault();
        vault.StoreSecret("sovereign-master", "ephemeral-test-pin-vault-unlock"u8);

        var pinReader = new PinVaultStatusReader(
            receiverVault: vault,
            configuration: null,
            statusJsonReader: static _ => Task.FromResult<string?>("""{"version":1,"entries":[{"name":"sovereign-master","receiver_present":true}]}"""),
            timeProvider: TimeProvider.System);

        var pool = new FakeCompartmentSlotPool(new CompartmentPoolSnapshot(
            Connected: true,
            Paused: false,
            PoolRamLimitBytes: 4096L * 1048576L,
            LiveRamUsedBytes: 1024L * 1048576L,
            PoolCpuLimitCores: 4.0,
            ActiveSlots: 2,
            ParkedSlots: 3,
            QueuedExecCount: 0,
            Slots: []));

        var resonance = new BrainResonanceCoordinator();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AspireAppState.ConfiguredUrlKey] = "http://localhost:18888",
                ["IntoChatOS:Kernel:ReplicaId"] = "os-a",
                ["IntoChatOS:Kernel:ReplicaStatus"] = "os-a:Healthy,os-b:Standby",
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton(pinReader)
            .AddSingleton<ICompartmentSlotPool>(pool)
            .AddSingleton(resonance)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<FakeAspireNeuron>();
        os.Register<AspireApp>();

        // Member caller cannot trigger roll-kernel; Owner standing triggers IAspire.Execute("os-b", "roll-kernel").
        var memberCaller = TestCallers.Stand(
            os.Edge.Person("member", "acct-member", OwnerBrain),
            Standing.Member);
        using (os.Edge.Enter(memberCaller))
        {
            var memberScreen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.aspire", "member-test"));
            await memberScreen.Dispatch(new Command(
                ".",
                "aspire.roll-kernel",
                JsonSerializer.SerializeToElement(new AspireRollKernel("os-b"), JsonSerializerOptions.Web)));
            await os.Idle();
            var memberWire = (await memberScreen.Read())!.View.GetRawText();
            Assert.Contains("Denied: roll-kernel requires Owner standing", memberWire, StringComparison.Ordinal);
        }

        Assert.Empty(FakeAspireNeuron.ExecutedCommands);

        using var ownerCaller = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));
        await using var ownerSession = await AppSession.OpenAsync<AspireApp>(os, brain: OwnerBrain, ct: Ct);
        await ownerSession.Send(new AspireRefreshObservatory(), Ct);
        await os.Idle();

        var wire = (await ownerSession.Refresh(Ct)).View.GetRawText();

        Assert.Contains("GI \\u00B7 S1", wire, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("os-a: Healthy", wire, StringComparison.Ordinal);
        Assert.Contains("os-b: Standby", wire, StringComparison.Ordinal);
        Assert.Contains("pin-vault: Unlocked (1/1)", wire, StringComparison.Ordinal);
        Assert.Contains("operator_pool: 2 active / 3 parked", wire, StringComparison.Ordinal);
        Assert.Contains("1024/4096 MB", wire, StringComparison.Ordinal);
        Assert.Contains("4 CPU", wire, StringComparison.Ordinal);
        Assert.Contains("aspire:roll-kernel", wire, StringComparison.Ordinal);

        await ownerSession.Send(new AspireRollKernel("os-b"), Ct);
        await os.Idle();

        Assert.Contains(("os-b", "roll-kernel"), FakeAspireNeuron.ExecutedCommands);
        var afterRollWire = (await ownerSession.Refresh(Ct)).View.GetRawText();
        Assert.Contains("Rolled os-b", afterRollWire, StringComparison.Ordinal);

        // Verify honest "Unavailable" fallback when ReplicaStatus is unset and IAspire is absent/empty.
        await using var unconfiguredOs = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        unconfiguredOs.Register<AspireApp>();
        using var unconfiguredOwner = unconfiguredOs.Edge.Enter(unconfiguredOs.Edge.Person("owner", "acct-owner", OwnerBrain));
        await using var unconfiguredSession = await AppSession.OpenAsync<AspireApp>(unconfiguredOs, brain: OwnerBrain, ct: Ct);
        await unconfiguredSession.Send(new AspireRefreshObservatory(), Ct);
        await unconfiguredOs.Idle();
        var unconfiguredWire = (await unconfiguredSession.Refresh(Ct)).View.GetRawText();
        Assert.Contains("os-a: Unavailable", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("os-b: Unavailable", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("pin-vault: Unavailable", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("operator_pool: Disconnected", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("Brain / GI Observatory", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("Venn Heads", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("Auto-Recompile", unconfiguredWire, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Observatory_BrainGiPanel_DisplaysVennHeadsAutoRecompileAndRecentReceipts()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection()
            .AddSingleton<IntoChat.OS.Modules.AI.Memory.IMemoryEmbedder>(new IntoChat.OS.Modules.AI.Memory.HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<IntoChat.OS.Modules.AI.Resonance.Application.BrainMindNeuron>();
        os.Register<IntoChat.OS.Modules.AI.Resonance.Application.ResonanceFieldNeuron>();
        os.Register<IntoChat.OS.Modules.AI.Decisions.DecisionGateNeuron>();
        os.Register<IntoChat.OS.Modules.Workspace.Session.CodebaseSessionNeuron>();
        os.Register<AspireApp>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        var gate = os.Brain.Get<IntoChat.OS.Modules.AI.Decisions.IDecisionGate>(
            IntoChat.OS.Modules.AI.Decisions.IDecisionGate.DefaultKey);

        // Record 3 outcomes on a domain so cold-start auto-compile triggers
        for (var i = 0; i < 3; i++)
        {
            _ = await gate.RecordOutcomeWithReceiptAsync(
                new IntoChat.OS.Modules.AI.Decisions.DecisionOutcome(
                    Domain: "aspire-gi-check",
                    ContextText: $"Orleans grain verification sample {i}",
                    Action: "use-orleans-grain-single-writer",
                    OutcomeScore: 1.0,
                    FeatureVector: null,
                    VectorRepresentation: "code-stack-768"),
                Ct);
        }

        // Attach a sample GI turn receipt to CodebaseSession
        var codebase = os.Brain.Get<IntoChat.OS.Modules.Apps.Session.ICodebaseSession>(
            IntoChat.OS.Modules.Apps.Session.ICodebaseSession.Key(OwnerBrain));
        _ = await codebase.AttachGiReceipt(
            new IntoChat.OS.Modules.AI.Resonance.GiTurnReceipt
            {
                TurnId = "obs-turn-1",
                TimestampUtc = TimeProvider.System.GetUtcNow(),
                UsedSystemOneFastPath = false,
                ExecutionPath = "system-2-assisted",
                DecisionGateMode = "VennCompiled",
                ActiveVennHeadId = "intochat/codebase-guardian",
                SelectedRoute = "use-orleans-grain-single-writer",
                Confidence = 0.94,
                GateLatencyMs = 0.31,
                WokenZettelCount = 2,
                WokenZettelIds = ["z-a", "z-b"],
                StoredEntityIds = ["ep-obs-1"],
                EstimatedTokensOffloaded = 220,
                ActiveSkillIds = ["intochat/codebase-guardian"],
                OutcomeStatus = "Positive",
                TriggeredRecompile = true,
                AutoCompileVersion = 1,
            },
            Ct);

        await using var session = await AppSession.OpenAsync<AspireApp>(os, brain: OwnerBrain, ct: Ct);
        await session.Send(new AspireRefreshObservatory(), Ct);
        await os.Idle();
        var wire = (await session.Refresh(Ct)).View.GetRawText();

        Assert.Contains("Brain / GI Observatory", wire, StringComparison.Ordinal);
        Assert.Contains("1 compiled", wire, StringComparison.Ordinal);
        Assert.Contains("auto-compile v", wire, StringComparison.Ordinal);
        Assert.Contains("1 recompile trigger(s)", wire, StringComparison.Ordinal);
        Assert.Contains("1 recent receipt(s)", wire, StringComparison.Ordinal);
        Assert.Contains("use-orleans-grain-single-writer", wire, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreatorApp_SurfacesScorecardAndEvalCertificate_And_PacksSkillBundle()
    {
        var resonance = new BrainResonanceCoordinator();
        var services = new ServiceCollection()
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]))
            .AddSingleton(resonance)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<FakeSkillPackagerNeuron>();
        os.Register<FakeMarketplaceNeuron>();
        os.Register<IntoChat.OS.Modules.UI.Controls.TabStripNeuron>();
        os.Register<IntoChat.OS.Modules.UI.Controls.SliderNeuron>();
        os.Register<IntoChat.OS.Modules.UI.Controls.QueryTableNeuron>();
        os.Register<CreatorApp>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));
        await using var session = await AppSession.OpenAsync<CreatorApp>(os, brain: OwnerBrain, ct: Ct);

        await session.Send(new CreatorPackSkill(CodebaseGuardianSkill.SkillId, "1.0.0", PublishToMarketplace: true), Ct);
        await os.Idle();

        var wire = (await session.Refresh(Ct)).View.GetRawText();

        Assert.Contains("GI \\u00B7 S1", wire, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Eval \\u00B7 intochat/codebase-guardian", wire, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("creator:obs:pack-skill", wire, StringComparison.Ordinal);
        Assert.Contains("Pass@1", wire, StringComparison.Ordinal);

        var marketplace = os.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", IMarketplace.Key));
        var stored = await marketplace.ReadSkill(CodebaseGuardianSkill.SkillId);
        Assert.NotNull(stored);
    }

    private sealed class FakeCompartmentSlotPool(CompartmentPoolSnapshot snapshot) : ICompartmentSlotPool
    {
        public Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
            => Task.FromResult(snapshot);

        public Task<CompartmentSlotLease> AcquireAsync(string holder, string projectSlugOrPath, string? branchName = null, IReadOnlyList<string>? extraAllowedHosts = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CompartmentExecResult> ExecAsync(string holder, string slotId, IReadOnlyList<string> command, string? workingDirectory = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<string> ReadReadOnlyMainFileAsync(string projectSlugOrPath, string relativePath, int? startLine = null, int? endLine = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    [Neuron("aspire")]
    private sealed class FakeAspireNeuron : Neuron, IAspire
    {
        public static List<(string Resource, string Command)> ExecutedCommands { get; } = [];

        public FakeAspireNeuron()
        {
            ExecutedCommands.Clear();
        }

        public Task<AspireResources> Resources() => Task.FromResult(new AspireResources(
            Connected: true,
            Items:
            [
                new AspireResource("os-a", "Container", null, [new AspireInstanceView("os-a-0", "Running", "Healthy", [], DateTimeOffset.UtcNow, null, [])]),
                new AspireResource("os-b", "Container", null, [new AspireInstanceView("os-b-0", "Running", "Standby", [], DateTimeOffset.UtcNow, null, [])]),
            ]));

        public Task<string[]> ConsoleLog(string resource, int tail = 50) => Task.FromResult<string[]>([]);

        public Task<AspireCommandResult> Execute(string resource, string command)
        {
            ExecutedCommands.Add((resource, command));
            return Task.FromResult(new AspireCommandResult(resource, command, Accepted: true, Message: "Blue/green roll completed."));
        }

        public Task RecordLogAsync(AspireLogEntry entry) => Task.CompletedTask;
        public Task RecordTraceAsync(AspireTraceSpan span) => Task.CompletedTask;
    }

    [Neuron("apps.skill-packager")]
    private sealed class FakeSkillPackagerNeuron : Neuron, ISkillPackager
    {
        public Task<SkillPackResult> PackAsync(string skillId, string version = "1.0.0", string? outputPath = null, CancellationToken ct = default)
        {
            var bundle = CodebaseGuardianSkill.Bundle;
            return Task.FromResult(new SkillPackResult(true, bundle, new SkillSafetyScanReport(true, [], bundle.Manifest.TotalSizeBytes, bundle.Sha256), bundle.Sha256));
        }

        public Task<SkillSafetyScanReport> VerifyAsync(SkillBundle bundle, CancellationToken ct = default)
            => Task.FromResult(new SkillSafetyScanReport(true, [], bundle.Manifest.TotalSizeBytes, bundle.Sha256));
    }

    [Neuron("apps.marketplace")]
    private sealed class FakeMarketplaceNeuron : Neuron, IMarketplace
    {
        private readonly Dictionary<string, SkillBundle> _skills = new(StringComparer.OrdinalIgnoreCase);

        public Task<MarketplaceListing[]> List() => Task.FromResult<MarketplaceListing[]>([]);
        public Task<MarketplaceListing?> Read(string publisher, string name) => Task.FromResult<MarketplaceListing?>(null);
        public Task Upsert(MarketplaceListing listing) => Task.CompletedTask;
        public Task Remove(string publisher, string name) => Task.CompletedTask;
        public Task<ExperienceManifest[]> ListExperiences() => Task.FromResult<ExperienceManifest[]>([]);
        public Task<ExperienceBundle?> ReadExperience(string experienceId) => Task.FromResult<ExperienceBundle?>(null);
        public Task UpsertExperience(ExperienceBundle bundle) => Task.CompletedTask;
        public Task RemoveExperience(string experienceId) => Task.CompletedTask;
        public Task<SkillManifest[]> ListSkills() => Task.FromResult(_skills.Values.Select(static s => s.Manifest).ToArray());
        public Task<SkillBundle?> ReadSkill(string skillId) => Task.FromResult(_skills.GetValueOrDefault(skillId));
        public Task UpsertSkill(SkillBundle bundle) { _skills[bundle.Manifest.SkillId] = bundle; return Task.CompletedTask; }
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => Task.FromResult<PublicProfileMetadata?>(null);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => Task.FromResult<PublicProfileMetadata[]>([]);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => Task.CompletedTask;
    }
}
