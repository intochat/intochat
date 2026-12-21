using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.Mesh;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.OS.Tests.Unit.Apps.Marketplace;

/// <summary>
/// DirectNeuronSessionDriver UI facts (#1054) verifying Marketplace micro-model skill cards,
/// <see cref="EvalCertificate"/> badges, <c>[EntityContract]</c> compatibility status, and 1-click install / inhibit / uninstall / Mesh share.
/// </summary>
public sealed class MarketplaceSkillUiFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Marketplace_SurfacesShippedSkills_EvalBadges_EntityCompatibility_And_OneClickInstallInhibitShare()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]));
        services.AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICapabilityCas, MemoryCapabilityCas>();
        services.AddSingleton<ICapabilitySatisfaction>(new PartialSatisfaction(["entity.docs.official"]));
        ShippedSkillCatalog.Register(services);

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services.BuildServiceProvider();
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<SkillMasteryNeuron>();
        os.Register<EntityPerceptionNeuron>();
        os.Register<TestMarketplaceGrainNeuron>();
        os.Register<TestSkillPackagerNeuron>();
        os.Register<TestBehaviorHostNeuron>();
        os.Register<TestMeshNeuron>();
        os.Register<MarketplaceApp>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        await using var session = await AppSession.OpenAsync<MarketplaceApp>(os, brain: OwnerBrain, ct: Ct);
        await session.Send(new MarketplaceOpen(Section: "skills"), Ct);
        await os.Idle();
        await session.Send(new MarketplaceSelectSkill(CodebaseGuardianSkill.SkillId), Ct);
        await os.Idle();
        await session.Send(new MarketplaceToggleVerificationDrawer(), Ct);
        await os.Idle();

        var view = await session.Refresh(Ct);
        var wire = view.View.GetRawText();

        Assert.Contains("intochat/codebase-guardian", wire, StringComparison.Ordinal);
        Assert.Contains("intochat/senior-csharp-ddd-architect", wire, StringComparison.Ordinal);
        Assert.Contains("Pass@1", wire, StringComparison.Ordinal);
        Assert.Contains("ECE", wire, StringComparison.Ordinal);
        Assert.Contains("Quality Checks", wire, StringComparison.Ordinal);
        Assert.Contains("entity.docs.official", wire, StringComparison.Ordinal);
        Assert.Contains("entity.vcs", wire, StringComparison.Ordinal);
        Assert.Contains("Needs access", wire, StringComparison.Ordinal);

        // Select meeting-zettelkasten (0 external contracts required) and 1-click install.
        await session.Send(new MarketplaceSelectSkill(MeetingZettelkastenSkill.SkillId), Ct);
        await os.Idle();

        var meetingBundle = MeetingZettelkastenSkill.Bundle;
        await session.Send(new MarketplaceInstallSkill(meetingBundle.Manifest.SkillId, meetingBundle.Sha256), Ct);
        await os.Idle();

        var afterInstallWire = (await session.Refresh(Ct)).View.GetRawText();
        Assert.Contains("Installed", afterInstallWire, StringComparison.Ordinal);

        // 1-click Mesh Share emits MeshSharedSkillCard via IMesh.
        await session.Send(new MarketplaceShareSkill(meetingBundle.Manifest.SkillId, "peer-alice"), Ct);
        await os.Idle();

        var mesh = os.Get<IMesh>(new NeuronId(OwnerBrain, MeshModule.ManifestName, IMesh.DefaultKey));
        var shared = await mesh.ListSharedSkills();
        var card = Assert.Single(shared);
        Assert.Equal(meetingBundle.Manifest.SkillId, card.SkillId);
        Assert.Equal(meetingBundle.Sha256, card.Sha256);

        // 1-click Inhibit applies -1.0f inhibition without deleting installed bundle.
        await session.Send(new MarketplaceInhibitSkill(meetingBundle.Manifest.SkillId), Ct);
        await os.Idle();

        var afterInhibitWire = (await session.Refresh(Ct)).View.GetRawText();
        Assert.Contains("Paused", afterInhibitWire, StringComparison.Ordinal);

        // 1-click Uninstall removes clean without leaving installed marker.
        await session.Send(new MarketplaceUninstallSkill(meetingBundle.Manifest.SkillId), Ct);
        await os.Idle();

        var afterUninstallWire = (await session.Refresh(Ct)).View.GetRawText();
        Assert.DoesNotContain("Paused", afterUninstallWire, StringComparison.Ordinal);
    }

    private sealed class PartialSatisfaction(string[] boundContracts) : ICapabilitySatisfaction
    {
        private readonly HashSet<string> _bound = new(boundContracts, StringComparer.OrdinalIgnoreCase);

        public Task<bool> Satisfied(string brain, string capability, CancellationToken ct)
            => Task.FromResult(_bound.Contains(capability));
    }

    [Neuron("behavior.host")]
    private sealed class TestBehaviorHostNeuron : Neuron, IBehaviorHost
    {
        private readonly Dictionary<string, BehaviorScriptManifest> _mounted = new(StringComparer.OrdinalIgnoreCase);

        public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
            => Task.FromResult(new BehaviorCapabilities(scriptId, BehaviorScriptCompilation.ComputeSha256(csharpSource), [], [], [], true, []));

        public Task<BehaviorMountResult> Mount(string scriptId, string csharpSource, string approvedSha256, string? experienceId = null, CancellationToken ct = default)
        {
            var manifest = new BehaviorScriptManifest(
                scriptId,
                approvedSha256,
                [],
                [],
                BehaviorMountStatus.Running,
                [],
                experienceId,
                DateTimeOffset.UtcNow,
                null,
                0,
                csharpSource);
            _mounted[scriptId] = manifest;
            return Task.FromResult(new BehaviorMountResult(true, manifest, []));
        }

        public Task<bool> Unmount(string scriptId, CancellationToken ct = default)
            => Task.FromResult(_mounted.Remove(scriptId));

        public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default)
            => Task.FromResult<BehaviorScriptManifest[]>([.. _mounted.Values]);
    }

    [Neuron("apps.skill-packager")]
    private sealed class TestSkillPackagerNeuron : Neuron, ISkillPackager
    {
        public Task<SkillPackResult> PackAsync(string skillId, string version = "1.0.0", string? outputPath = null, CancellationToken ct = default)
        {
            var bundle = ShippedSkillCatalog.FindById(skillId) ?? SeniorCSharpDddArchitectSkill.Bundle;
            return Task.FromResult(new SkillPackResult(true, bundle, new SkillSafetyScanReport(true, [], bundle.Manifest.TotalSizeBytes, bundle.Sha256), bundle.Sha256));
        }

        public Task<SkillSafetyScanReport> VerifyAsync(SkillBundle bundle, CancellationToken ct = default)
            => Task.FromResult(new SkillSafetyScanReport(true, [], bundle.Manifest.TotalSizeBytes, bundle.Sha256));
    }

    [Neuron(MeshModule.ManifestName)]
    private sealed class TestMeshNeuron : Neuron, IMesh
    {
        private readonly List<MeshSharedSkillCard> _shared = [];
        private long _epoch;
        private long _sequence;

        public Task<MeshStatusSnapshot> Status() => Task.FromResult(new MeshStatusSnapshot(_epoch, [], _sequence));
        public Task<MeshStatusSnapshot> RegisterPeer(MeshPeerTarget peer) => Task.FromResult(new MeshStatusSnapshot(_epoch, [peer], _sequence));
        public Task<MeshStatusSnapshot> RevokePeer(string peerId) => Task.FromResult(new MeshStatusSnapshot(++_epoch, [], _sequence));
        public Task<long> BumpRevocationEpoch() => Task.FromResult(++_epoch);
        public Task RecordReplication(long sequence) { _sequence = Math.Max(_sequence, sequence); return Task.CompletedTask; }

        public Task<MeshSharedSkillCard[]> ListSharedSkills() => Task.FromResult<MeshSharedSkillCard[]>([.. _shared]);

        public Task<MeshSharedSkillReceipt> ShareSkillToPeer(string peerId, MeshSharedSkillCard card)
        {
            _shared.Add(card);
            return Task.FromResult(new MeshSharedSkillReceipt(peerId, card.SkillId, card.Sha256, true, ++_sequence, DateTimeOffset.UtcNow));
        }

        public Task<MeshSharedSkillReceipt> ReceiveSharedSkill(MeshSharedSkillCard card)
        {
            _shared.Add(card);
            return Task.FromResult(new MeshSharedSkillReceipt(card.SourcePeerId ?? string.Empty, card.SkillId, card.Sha256, true, ++_sequence, DateTimeOffset.UtcNow));
        }
    }

    [Neuron("apps.marketplace")]
    private sealed class TestMarketplaceGrainNeuron : Neuron, IMarketplace
    {
        private readonly MarketplaceGrain _grain;
        private readonly ContextCallerAmbient _callerAmbient = new();

        public TestMarketplaceGrainNeuron(IServiceProvider? services = null)
        {
            var catalog = services?.GetService<FeatureCatalog>();
            var shippedSkills = services?.GetService<IEnumerable<ShippedSkillRegistration>>();
            var time = services?.GetService<TimeProvider>();
            _grain = new MarketplaceGrain(new InMemoryState(), catalog, _callerAmbient, time, cas: null, shippedSkills: shippedSkills);
        }

        private MarketplaceGrain WithCaller()
        {
            _callerAmbient.Current = Context.Caller;
            return _grain;
        }

        public Task<MarketplaceListing[]> List() => WithCaller().List();
        public Task<MarketplaceListing?> Read(string publisher, string name) => WithCaller().Read(publisher, name);
        public Task Upsert(MarketplaceListing listing) => WithCaller().Upsert(listing);
        public Task Remove(string publisher, string name) => WithCaller().Remove(publisher, name);
        public Task<ExperienceManifest[]> ListExperiences() => WithCaller().ListExperiences();
        public Task<ExperienceBundle?> ReadExperience(string experienceId) => WithCaller().ReadExperience(experienceId);
        public Task UpsertExperience(ExperienceBundle bundle) => WithCaller().UpsertExperience(bundle);
        public Task RemoveExperience(string experienceId) => WithCaller().RemoveExperience(experienceId);
        public Task<SkillManifest[]> ListSkills() => WithCaller().ListSkills();
        public Task<SkillBundle?> ReadSkill(string skillId) => WithCaller().ReadSkill(skillId);
        public Task UpsertSkill(SkillBundle bundle) => WithCaller().UpsertSkill(bundle);
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => WithCaller().ReadPublicProfile(handle);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => WithCaller().SearchPublicProfiles(prefix, take);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => WithCaller().UpsertPublicProfile(profile);

        private sealed class ContextCallerAmbient : ICallerAmbient
        {
            public Caller? Current { get; set; }
        }

        private sealed class InMemoryState : IPersistentState<MarketplaceState>
        {
            public MarketplaceState State { get; set; } = new();
            public string Etag => "test";
            public bool RecordExists { get; private set; }
            public Task ClearStateAsync() { State = new(); RecordExists = false; return Task.CompletedTask; }
            public Task ReadStateAsync() => Task.CompletedTask;
            public Task WriteStateAsync() { RecordExists = true; return Task.CompletedTask; }
        }
    }
}
