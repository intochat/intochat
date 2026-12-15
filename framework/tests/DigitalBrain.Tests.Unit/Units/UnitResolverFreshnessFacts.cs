using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Units;

namespace DigitalBrain.Tests.Unit.Units;

public sealed class UnitResolverFreshnessFacts
{
    private const string SourceKey = "Me.Test";
    private const string Alias = "week";

    private static readonly BrainId Brain = NeuronId.Parse("uf/x/y").Brain;

    [State(Alias)]
    public sealed record WeekState(int Count = 0)
    {
        public WeekState() : this(0) { }
    }

    private static readonly SynapseCatalog Catalog = SynapseCatalog.Scan([typeof(WeekState)]);

    private static BuildImage Image(string hash, string? abi) =>
        new(new BuildRef(SourceKey, hash), "TestAsm", [1], [2], abi);

    private static StoredBuild Build(string hash, string? abi, string? rebuildReason = null) =>
        new(Image(hash, abi), new Dictionary<string, string> { ["Test.cs"] = "// source" }, null, [Alias],
            new Dictionary<string, string> { [Alias] = "needs" }, rebuildReason);

    private static UnitResolver Resolver(FakeDeployment deployment, FakeRebuilder rebuilder, FakeLoader loader, string abi = "abi-2") =>
        new(
            loader,
            new SynapseCatalogSource(SynapseCatalog.Scan()),
            new LiveBindings(),
            _ => new FakeSources(),
            _ => deployment,
            () => abi,
            rebuilder: rebuilder);

    [Fact]
    public async Task AStaleBuildIsNeverLoadedAndIsRebuiltFromSourceIntoAHealthyHandle()
    {
        var deployment = new FakeDeployment(Build("old", "abi-1"), fresh: Build("new", "abi-2"));
        var rebuilder = new FakeRebuilder(deployment);
        var loader = new FakeLoader("abi-2");
        var resolver = Resolver(deployment, rebuilder, loader);

        using var handle = await resolver.Resolve(Brain, Alias, UnitView.Live, TestContext.Current.CancellationToken);

        Assert.NotNull(handle);
        Assert.Equal("new", handle.Build.Hash);
        Assert.Equal(1, rebuilder.Calls);
        Assert.Equal("new", deployment.Live.Ref.Hash);
        Assert.Equal(StoredBuild.ContractAbiChanged, deployment.Marked);
        Assert.Equal(["new"], loader.Acquired);
    }

    [Fact]
    public async Task ALegacyBuildWithoutAContractAbiHashIsRebuiltFromSourceAndNeverLoaded()
    {
        var deployment = new FakeDeployment(Build("legacy", null), fresh: Build("new", "abi-2"));
        var rebuilder = new FakeRebuilder(deployment);
        var loader = new FakeLoader("abi-2");
        var resolver = Resolver(deployment, rebuilder, loader);

        using var handle = await resolver.Resolve(Brain, Alias, UnitView.Live, TestContext.Current.CancellationToken);

        Assert.NotNull(handle);
        Assert.Equal(["new"], loader.Acquired);
        Assert.Equal(1, rebuilder.Calls);
    }

    [Fact]
    public async Task AFreshBuildLoadsWithoutAnyRebuild()
    {
        var deployment = new FakeDeployment(Build("new", "abi-2"), fresh: null);
        var rebuilder = new FakeRebuilder(deployment);
        var loader = new FakeLoader("abi-2");
        var resolver = Resolver(deployment, rebuilder, loader);

        using var handle = await resolver.Resolve(Brain, Alias, UnitView.Live, TestContext.Current.CancellationToken);

        Assert.NotNull(handle);
        Assert.Equal(0, rebuilder.Calls);
        Assert.Equal(["new"], loader.Acquired);
    }

    [Fact]
    public async Task ARefusedBuildIsNotRebuiltAndResolvesToNull()
    {
        var deployment = new FakeDeployment(Build("refused", "abi-2", "banned api"), fresh: null);
        var rebuilder = new FakeRebuilder(deployment);
        var loader = new FakeLoader("abi-2");
        var resolver = Resolver(deployment, rebuilder, loader);

        Assert.Null(await resolver.Resolve(Brain, Alias, UnitView.Live, TestContext.Current.CancellationToken));
        Assert.Equal(0, rebuilder.Calls);
        Assert.Empty(loader.Acquired);
    }

    [Fact]
    public async Task ARebuildThatDoesNotProduceAFreshBuildStopsAfterTheBoundedAttempt()
    {
        var deployment = new FakeDeployment(Build("old", "abi-1"), fresh: Build("still-old", "abi-1"));
        var rebuilder = new FakeRebuilder(deployment);
        var loader = new FakeLoader("abi-2");
        var resolver = Resolver(deployment, rebuilder, loader);

        Assert.Null(await resolver.Resolve(Brain, Alias, UnitView.Proposed, TestContext.Current.CancellationToken));
        Assert.Equal(2, rebuilder.Calls);
        Assert.Empty(loader.Acquired);
    }

    [Fact]
    public async Task TheLoaderRefusesAnImageWhoseAbiIsNotCurrentAndTheResolverMarksItStale()
    {
        // The stored build claims the current ABI, but the bytes were compiled against another one: the loader refuses
        // the image, the resolver marks it stale and rebuilds from source rather than loading stale code.
        var deployment = new FakeDeployment(Build("new", "abi-2"), fresh: Build("rebuilt", "abi-2"));
        deployment.SetFreshOnRebuild(Build("rebuilt", "abi-2"));
        var rebuilder = new FakeRebuilder(deployment);
        var loader = new FakeLoader("abi-2") { RefuseFirstImage = true };
        var resolver = Resolver(deployment, rebuilder, loader);

        using var handle = await resolver.Resolve(Brain, Alias, UnitView.Live, TestContext.Current.CancellationToken);

        Assert.NotNull(handle);
        Assert.Equal("rebuilt", handle.Build.Hash);
        Assert.Equal(1, rebuilder.Calls);
        Assert.Equal(StoredBuild.ContractAbiChanged, deployment.Marked);
    }

    private sealed class FakeSources : ISources
    {
        public Task<AliasConflict?> Claim(string sourceKey, IReadOnlyList<string> aliases, CancellationToken ct = default) => Task.FromResult<AliasConflict?>(null);
        public Task Release(string sourceKey, IReadOnlyList<string> aliases, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string?> OwnerOf(string alias, CancellationToken ct = default) => Task.FromResult<string?>(SourceKey);
        public Task<IReadOnlyList<string>> Keys(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([SourceKey]);
    }

    private sealed class FakeDeployment(StoredBuild live, StoredBuild? fresh) : IUnitDeployment
    {
        public StoredBuild Live { get; private set; } = live;
        public string? Marked { get; private set; }
        public string? Refused { get; private set; }

        public void SetFreshOnRebuild(StoredBuild next) => _fresh = next;

        private StoredBuild? _fresh = fresh;

        public void PromoteFresh()
        {
            if (_fresh is { } next)
            {
                Live = next;
            }
        }

        public Task<string?> MarkStale(string currentContractAbiHash, CancellationToken ct = default)
        {
            Marked = StoredBuild.ContractAbiChanged;
            return Task.FromResult<string?>(Live.StaleAgainst(currentContractAbiHash));
        }

        public Task<DeployOutcome> Propose(StoredBuild build, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindings, CancellationToken ct = default) =>
            Task.FromResult(new DeployOutcome(DeployStatus.Deployed, build.Ref.Hash, [], new Dictionary<string, InstallOutcome>(), null));

        public Task<BuildRef?> Ref(UnitView view, CancellationToken ct = default) => Task.FromResult<BuildRef?>(Live.Ref);
        public Task<StoredBuild?> Build(string hash, CancellationToken ct = default) => Task.FromResult<StoredBuild?>(Live.Ref.Hash == hash ? Live : null);
        public Task<UnitSourceView?> Source(CancellationToken ct = default) => Task.FromResult<UnitSourceView?>(null);

        public Task Refuse(string hash, string reason, CancellationToken ct = default)
        {
            Refused = reason;
            return Task.CompletedTask;
        }

        public Task Retire(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeRebuilder(FakeDeployment deployment) : IUnitSourceRebuilder
    {
        public int Calls { get; private set; }

        public Task<bool> Rebuild(BrainId brain, string sourceKey, CancellationToken ct = default)
        {
            Calls++;
            deployment.PromoteFresh();
            return Task.FromResult(true);
        }
    }

    private sealed class FakeLoader(string currentAbi) : IUnitLoader
    {
        public List<string> Acquired { get; } = [];
        public bool RefuseFirstImage { get; init; }
        private bool _refused;

        public UnitHandle? TryAcquire(BuildRef build) => null;

        public UnitHandle Acquire(BuildImage image)
        {
            if (image.ContractAbiHash != currentAbi || (RefuseFirstImage && !_refused))
            {
                _refused = true;
                throw new UnitRefusedException(image.Ref, StoredBuild.ContractAbiChanged);
            }

            Acquired.Add(image.Ref.Hash);
            return new UnitHandle(image.Ref, Catalog, null);
        }

        public IReadOnlyList<BuildRef> Lingering() => [];
        public SynapseCatalog? CatalogOf(Type stateRecord) => null;
        public event Action<BuildRef, IReadOnlyList<Type>>? Loaded { add { } remove { } }
        public event Action<BuildRef, IReadOnlyList<Type>>? Unloading { add { } remove { } }
    }
}
