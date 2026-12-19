using DigitalBrain.Components;
using DigitalBrain.Kernel;
using DigitalBrain.Units;
using DigitalBrain.Runtime.Synapses.Tests.Unit.Compile;

namespace DigitalBrain.Runtime.Synapses.Tests.Unit.Host;

[Capability("stage-read", 1)]
public interface IStageRead
{
    Task<int> Count(CancellationToken ct);
}

internal static class HostDeployHarness
{
    internal const string Key = "Me.Budget";

    internal const string NetLeak = "\npublic static class Leak { public static object Client() => new System.Net.Http.HttpClient(); }";

    internal static readonly NoBindings None = new();

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static BrainId Brain(string name) => NeuronId.Parse($"{name}/x/y").Brain;

    internal static SynapseSource Source(string text) => new(Key, new Dictionary<string, string> { ["Budget.cs"] = text }, null);

    internal static UnitDeployer Host(Installs installs, FakeDeployment? deployment = null)
    {
        var loader = new UnitLoader();
        var compiler = new SynapseCompiler(ReferenceSet.FromDefaultContext(), [], withoutBannedApis: true);
        var sources = new FakeSources();
        var dep = deployment ?? new FakeDeployment(installs);
        return new UnitDeployer(compiler, loader, _ => sources, _ => dep);
    }

    internal sealed class NoBindings : Dictionary<string, IReadOnlyDictionary<string, string>>;

    internal sealed class FakeSources : ISources
    {
        public Task<AliasConflict?> Claim(string sourceKey, IReadOnlyList<string> aliases, CancellationToken ct = default) => Task.FromResult<AliasConflict?>(null);
        public Task Release(string sourceKey, IReadOnlyList<string> aliases, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string?> OwnerOf(string alias, CancellationToken ct = default) => Task.FromResult<string?>("Me.Budget");
        public Task<IReadOnlyList<string>> Keys(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(["Me.Budget"]);
    }

    internal sealed class FakeDeployment(Installs installs) : IUnitDeployment
    {
        public StoredBuild? LastBuild { get; private set; }
        public StoredBuild? StagedBuild { get; private set; }

        public async Task<DeployOutcome> Propose(StoredBuild build, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindings, CancellationToken ct = default)
        {
            if (installs.Ask)
            {
                StagedBuild = build;
                var p = build.Aliases.ToDictionary(a => a, a => new InstallOutcome(InstallStatus.Pending, "", "plan-1"));
                return new DeployOutcome(DeployStatus.Staged, build.Ref.Hash, [], p, null);
            }
            LastBuild = build;
            var outcomes = new Dictionary<string, InstallOutcome>(build.Aliases.Count);
            foreach (var alias in build.Aliases)
            {
                outcomes[alias] = await installs.Install(new InstallRequest(alias, new Dictionary<string, string>()), ct);
            }
            return new DeployOutcome(DeployStatus.Deployed, build.Ref.Hash, [], outcomes, null);
        }

        public Task<BuildRef?> Ref(UnitView view, CancellationToken ct = default) =>
            Task.FromResult<BuildRef?>(view == UnitView.Proposed && StagedBuild != null ? StagedBuild.Ref : LastBuild?.Ref);
        public Task<StoredBuild?> Build(string hash, CancellationToken ct = default) => Task.FromResult(LastBuild?.Ref.Hash == hash ? LastBuild : null);
        public Task<UnitSourceView?> Source(CancellationToken ct = default) =>
            Task.FromResult(LastBuild is not null ? new UnitSourceView(LastBuild.Ref.SourceKey, LastBuild.Ref.Hash, LastBuild.Files, LastBuild.Icon, LastBuild.Aliases, DateTimeOffset.UtcNow, LastBuild.RebuildReason) : null);
        public Task<string?> MarkStale(string currentContractAbiHash, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task Refuse(string hash, string reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task Retire(CancellationToken ct = default) => Task.CompletedTask;
    }

    internal sealed class Installs : IInstalls
    {
        public bool Ask { get; set; }

        public Task<InstallOutcome> Install(InstallRequest request, CancellationToken ct) =>
            Task.FromResult(Ask ? new InstallOutcome(InstallStatus.Pending, "", "plan-1") : new InstallOutcome(InstallStatus.Updated, "", null));

        public Task<string?> Validate(InstallRequest request, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task Retire(string alias, CancellationToken ct) => Task.CompletedTask;
        public Task CancelPending(string alias, CancellationToken ct) => Task.CompletedTask;
        public Task Uninstall(string alias, CancellationToken ct = default) => Task.CompletedTask;
        public Task Rewire(string alias, CancellationToken ct = default) => Task.CompletedTask;
        public Task BindComponent(ComponentId component, Binding[] bindings, CancellationToken ct = default) => Task.CompletedTask;
        public Task<InstallRecord?> Describe(string alias, CancellationToken ct) =>
            Task.FromResult<InstallRecord?>(new InstallRecord(alias, "", new Dictionary<string, string>(), [], DateTimeOffset.UnixEpoch));
        public Task<IReadOnlyList<InstallRecord>> List(CancellationToken ct) => Task.FromResult<IReadOnlyList<InstallRecord>>([]);
        public Task<IReadOnlyList<PendingInstall>> Pending(CancellationToken ct) => Task.FromResult<IReadOnlyList<PendingInstall>>([]);
    }
}
