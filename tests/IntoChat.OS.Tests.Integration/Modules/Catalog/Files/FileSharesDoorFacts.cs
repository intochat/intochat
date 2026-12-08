using DigitalBrain.Access;
using IntoChat.OS.Tests;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Contracts;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Codes;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Runtime;
using IntoChat.OS.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Files;

// The door of a brain's shared files is the one thing a person of another brain can reach. These facts prove it is
// exactly that wide: each denial case differs from the served case in one respect only.
public sealed class FileSharesDoorFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal const string Ada = "ada";
    internal const string Ben = "ben";
    internal const string Eve = "eve";

    [Fact]
    public async Task ViewerReadsThroughRelayAndDoorEnforcesRelayPersonScreenConfinementAndAuditInvariants()
    {
        await using var world = await World.Start();

        // Owner-only sharing & existing workspace path checks
        using (As(Ada, kind: Who.App)) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Share(Ben, "/work/trip", ShareRole.Viewer)); }
        using (As(Ada, kind: Who.Agent)) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Share(Ben, "/work/trip", ShareRole.Viewer)); }
        using (As(Ben, brain: Ada)) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Share(Ben, "/work/trip", ShareRole.Viewer)); }
        using (As(Ben, brain: Ada)) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Shares()); }
        using (As(Ada))
        {
            Assert.Empty(await world.Door(Ada).Shares());
            foreach (var badShare in new[] { "/local/trip", "/work", "/work/nothing-here" })
            {
                await Assert.ThrowsAsync<ArgumentException>(() => world.Door(Ada).Share(Ben, badShare, ShareRole.Viewer));
            }
        }

        var id = await world.ShareTrip(ShareRole.Viewer);

        // Direct door bypass, non-person callers, unlisted neurons, and uninvited persons are refused
        using (As(Ben))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Read(id, "day1/a.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Prober(Ben).ReadDoor(Ada, id, "day1/a.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Prober(Ben).ReadDoorThroughInner(Ada, id, "day1/a.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Prober(Ben).ReadThroughRelay(Ada, id, "day1/a.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Mine(Ben).Write(Ada, id, "day1/b.txt", "from ben"u8.ToArray()));
        }
        using (As(Eve))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Read(id, "day1/a.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Mine(Eve).Read(Ada, id, "day1/a.txt"));
        }
        using (As(Ben, brain: Eve))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Read(id, "day1/a.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Mine(Eve).Read(Ada, id, "day1/a.txt"));
        }
        foreach (var kind in new[] { Who.App, Who.Agent })
        {
            using var notPerson = As(Ben, kind: kind);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Mine(Ben).Read(Ada, id, "day1/a.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Read(id, "day1/a.txt"));
        }

        // Valid viewer read + audit + missing file isolation
        using (As(Ben))
        {
            var bytes = await world.Mine(Ben).Read(Ada, id, "day1/a.txt");
            Assert.Equal("hello", Encoding.UTF8.GetString(bytes!));
        }
        var served = Assert.Single(await world.Served());
        Assert.Equal(new FileShareServed(id, Ben, "/work/trip/day1/a.txt", Write: false), served);

        using (As(Ben))
        {
            var listed = await world.Mine(Ben).List(Ada, id, "");
            Assert.Contains(listed, entry => entry is { Path: "day1", IsFolder: true });
            Assert.Null(await world.Mine(Ben).Read(Ada, id, "secret.txt"));
        }

        // Editor write, path confinement, size cap, and unshare pointer cleanup
        var editor = await world.ShareTrip(ShareRole.Editor);
        using (As(Ben))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Mine(Ben).Read(Ada, id, "day1/a.txt"));
            foreach (var escape in new[] { "../private/secret.txt", "/work/private/secret.txt", "day1/../../private/secret.txt", "/local/secret.txt" })
            {
                await Assert.ThrowsAsync<ArgumentException>(() => world.Mine(Ben).Read(Ada, editor, escape));
                await Assert.ThrowsAsync<ArgumentException>(() => world.Mine(Ben).Write(Ada, editor, escape, [1]));
            }
            await Assert.ThrowsAnyAsync<Exception>(() => world.Mine(Ben).Write(Ada, editor, "day1/big.bin", new byte[16 * 1024 * 1024 + 1]));
            var written = await world.Mine(Ben).Write(Ada, editor, "day1/b.txt", "from ben"u8.ToArray());
            Assert.Equal(Ben, written.ModifiedBy);

            await world.Mine(Ben).Add(Ada, editor);
            Assert.Single(await world.Mine(Ben).Pointers());
        }
        Assert.Equal("from ben", await File.ReadAllTextAsync(world.OwnerFile("/work/trip/day1/b.txt"), Ct));
        Assert.False(File.Exists(world.OwnerFile("/work/trip/day1/big.bin")));

        using (As(Ada)) { await world.Door(Ada).Unshare(editor); }
        using (As(Ben))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Mine(Ben).Read(Ada, editor, "day1/a.txt"));
            Assert.Empty(await world.Mine(Ben).Pointers());
        }

        // Broken share on folder rename
        await world.ShareTrip(ShareRole.Viewer);
        using (As(Ada))
        {
            await world.RenameOwnerFolder("trip", "trip-moved");
            Assert.True(Assert.Single(await world.Door(Ada).Shares()).Broken);
        }
    }

    [Fact]
    public async Task A_behavior_authored_at_run_time_cannot_take_the_friend_side_neurons_type()
    {
        await using var world = await World.Start();
        var id = await world.ShareTrip(ShareRole.Viewer);

        // A runtime behavior script cannot compile/mount references to the door or silo neuron seam.
        var doorCallerSource = """
            using DigitalBrain.Runtime.Orleans.Hosting;

            _ = typeof(SiloNeurons);
            """;

        // Even valid behavior script code runs under a least-privilege script identity and cannot bypass SharedWithMeNeuron.
        var validBehaviorSource = """
            using DigitalBrain.Time;

            await foreach (var ev in Brain.On<Tick>(ct: ct))
            {
                _ = ev.Signal.At;
            }
            """;

        using (As(Ben))
        {
            var refused = await world.BehaviorHost(Ben).InspectCapabilities("forged-relay", doorCallerSource, TestContext.Current.CancellationToken);
            Assert.False(refused.IsValid);

            var validCaps = await world.BehaviorHost(Ben).InspectCapabilities("ben-listener", validBehaviorSource, TestContext.Current.CancellationToken);
            Assert.True(validCaps.IsValid);
            var mounted = await world.BehaviorHost(Ben).Mount("ben-listener", validBehaviorSource, validCaps.Sha256, ct: TestContext.Current.CancellationToken);
            Assert.True(mounted.Succeeded);

            // The compiled SharedWithMeNeuron stays hosted at files.shared-with-me, and ProberNeuron still cannot drive it.
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Prober(Ben).ReadThroughRelay(Ada, id, "day1/a.txt"));
            var bytes = await world.Mine(Ben).Read(Ada, id, "day1/a.txt");
            Assert.Equal("hello", Encoding.UTF8.GetString(bytes!));
        }
    }

    [Fact]
    public async Task ShareRefusesAnAccountThatIsOnlyInTheOldProfileList()
    {
        await using var world = await World.Start(
            seedProfileFriends:
                """[{"brainId":"eve","handle":"eve","displayName":"Eve","scope":"friends","account":"eve","confirmed":false}]""",
            forAccount: Ada);

        using var ada = As(Ada);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => world.Door(Ada).Share(Eve, "/work/trip", ShareRole.Viewer));
    }

    // Every silo's edge stamps through the one Orleans ambient, so the edge of the world last started serves them all.
    internal static IDisposable As(string account, string? brain = null, Who kind = Who.Person)
        => World.Edge.Enter(Stamp.Of(World.Edge, kind, new BrainId(brain ?? account), account, app: $"{brain ?? account}/apps/calculator"));

    internal sealed class World(DoorFixture fixture, INeuronRuntime runtime) : IAsyncDisposable
    {
        internal static EdgeAuthority Edge { get; private set; } = null!;

        public static async Task<World> Start(
            DigitalBrain.Testing.Conformance.Host.OffsetClock? clock = null,
            string? seedProfileFriends = null,
            string? forAccount = null)
        {
            var fixture = new DoorFixture();
            var runtime = await fixture.Start(NeuronRuntimeKind.Silo, Ct,
                siloServices: clock is null ? null : DigitalBrain.Testing.Conformance.Host.OrleansRun.ClockServices(clock));
            var world = new World(fixture, runtime);
            Edge = runtime.Edge;
            if (!string.IsNullOrWhiteSpace(seedProfileFriends) && !string.IsNullOrWhiteSpace(forAccount))
            {
                await world.SeedProfileFriends(forAccount, seedProfileFriends);
            }
            await world.Seed();
            await world.Befriend(Ada, Ben);
            return world;
        }

        public INeuronRuntime Runtime => runtime;

        // The silo delivers a published fact on a later turn: asks until it holds, for at most ten seconds.
        public static async Task Eventually(Func<Task<bool>> holds, string what)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (!await holds())
            {
                Assert.True(DateTime.UtcNow < deadline, $"Not within ten seconds: {what}");
                await Task.Delay(50, Ct);
            }
        }

        public Task NoSharesLeft(string brain) => Eventually(async () =>
        {
            using (As(brain)) { return (await Door(brain).Shares()).Length == 0; }
        }, $"the door of {brain} holds no share");

        // The offers registry answers only inside the cluster: asked as the kernel of that brain.
        public async Task<DigitalBrain.Components.Role?> OfferTo(string brain, NeuronId resource, string account)
        {
            using var kernel = Edge.EnterKernel(new BrainId(brain));
            return await SiloNeurons.Get<DigitalBrain.Components.IOffers>(runtime.Services, new NeuronId(new BrainId(brain), "component.offers", DigitalBrain.Components.IOffers.DefaultKey))
                .RoleOf(resource, account, Ct);
        }

        // The roster of this brain loses every friend with no fact published and no offer revoked: its stored record is
        // replaced while it sleeps.
        public async Task ForgetFriendsWithoutSayingSo(string brain)
        {
            await runtime.Deactivate(FriendsDefaults.Id(brain));
            var journal = runtime.Services.GetRequiredService<IBrainJournalWriter>();
            var grainId = $"neuron.host/{brain}/{FriendsDefaults.TypeName}/{FriendsDefaults.KeyPart}";
            var stored = await journal.ReadState(brain, grainId, "state", Ct) ?? throw new InvalidOperationException($"{brain} has no roster yet.");
            var roster = JsonSerializer.Deserialize(stored.Record.Span, FriendsJson.Default.FriendsRecord)!;
            roster.Friends = [];
            var bytes = JsonSerializer.SerializeToUtf8Bytes(roster, FriendsJson.Default.FriendsRecord);
            await journal.Append(brain, new JournalStateWrite(grainId, "state", JournalStateChange.Write, stored.ETag, bytes, stored.StateType), "", [], Ct);
        }

        public IFileShares Door(string brain) => SiloNeurons.Get<IFileShares>(runtime.Services, FileSharesDefaults.Id(brain));
        public ISharedWithMe Mine(string brain) => SiloNeurons.Get<ISharedWithMe>(runtime.Services, SharedWithMeDefaults.Key(brain));
        public IFriends Friends(string brain) => SiloNeurons.Get<IFriends>(runtime.Services, FriendsDefaults.Id(brain));
        public IProfile Profile(string brain) => SiloNeurons.Get<IProfile>(runtime.Services, new NeuronId(new BrainId(brain), "os.profile", "profile"));
        public IUserSettings Settings(string brain) => SiloNeurons.Get<IUserSettings>(runtime.Services, IUserSettings.Key(new BrainId(brain)));
        public IBehaviorHost BehaviorHost(string brain) => SiloNeurons.Get<IBehaviorHost>(runtime.Services, new NeuronId(new BrainId(brain), "behavior.host", IBehaviorHost.DefaultKey));
        public IConversation Conversation(string brain, ConversationId id)
            => SiloNeurons.Get<IConversation>(runtime.Services, new NeuronId(new BrainId(brain), IConversation.Type, IConversation.KeyOf(id)));
        public IThreadDirectory Sessions(string brain)
            => SiloNeurons.Get<IThreadDirectory>(runtime.Services, new NeuronId(new BrainId(brain), IntoChat.OS.Modules.Flutter.Conversations.Threads.Type, IThreadDirectory.DefaultKey));

        public async Task<ConversationId> NewConversation(string brain, string title, params ConversationEntry[] seedEntries)
        {
            var id = ConversationId.New();
            using (As(brain)) { await Sessions(brain).Create(id.Value, title); }
            if (seedEntries.Length > 0)
            {
                await SeedConversationLog(brain, id, seedEntries);
            }
            return id;
        }

        public async Task SeedConversationLog(string brain, ConversationId id, params ConversationEntry[] entries)
        {
            var journal = runtime.Services.GetRequiredService<IBrainJournalWriter>();
            await journal.Claim(brain, Ct);
            var state = new IntoChat.OS.Modules.AI.Conversations.ConversationState
            {
                Revision = 1,
                Participants = [new Participant.Human(new AccountId(brain))],
                Log = ConversationLog.Append([], 1, entries),
                Imported = true,
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(state, ConversationJsonContext.Default.ConversationState);
            var grainId = $"neuron.host/{brain}/{IConversation.Type}/{IConversation.KeyOf(id)}";
            await journal.Append(
                brain,
                new JournalStateWrite(grainId, "state", JournalStateChange.Write, null, bytes, null),
                "",
                [],
                Ct);
        }

        public async Task SeedForgedGroupInvite(string brain, GroupInvite forged)
        {
            var journal = runtime.Services.GetRequiredService<IBrainJournalWriter>();
            await journal.Claim(brain, Ct);
            var state = new FriendsRecord { Friends = [], Groups = [forged] };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(state, FriendsJson.Default.FriendsRecord);
            var grainId = $"neuron.host/{brain}/{FriendsDefaults.TypeName}/{FriendsDefaults.KeyPart}";
            await journal.Append(
                brain,
                new JournalStateWrite(grainId, "state", JournalStateChange.Write, null, bytes, null),
                "",
                [],
                Ct);
        }

        // One makes a code, the other redeems it.
        public async Task Befriend(string minter, string redeemer)
        {
            Code code;
            using (As(minter)) { code = await Friends(minter).Mint(); }
            using (As(redeemer)) { await Friends(redeemer).Redeem(code); }
        }

        private async Task SeedProfileFriends(string account, string friendsArrayJson)
        {
            var journal = runtime.Services.GetRequiredService<IBrainJournalWriter>();
            await journal.Claim(account, Ct);
            var profileJson = $$"""{"handle":"{{account}}","displayName":"{{account}}","bio":"","pinnedApps":[],"posts":[],"avatarUrl":"","friends":{{friendsArrayJson}},"sharedApps":[]}""";
            var grainId = $"neuron.host/{account}/os.profile/profile";
            await journal.Append(
                account,
                new JournalStateWrite(grainId, "state", JournalStateChange.Write, null, Encoding.UTF8.GetBytes(profileJson), null),
                "",
                [],
                Ct);
        }

        public IProber Prober(string brain) => SiloNeurons.Get<IProber>(runtime.Services, $"{brain}/outer");

        public async Task<string> ShareTrip(ShareRole role)
        {
            using var ada = As(Ada);
            return (await Door(Ada).Share(Ben, "/work/trip", role)).Id;
        }

        public Task<IReadOnlyList<FileShareServed>> Served()
            => runtime.Signals<FileShareServed>(FileSharesDefaults.Id(Ada), Ct);

        // Ada's workspace folder on disk: the files the owner has, put there and read back as the owner's own files.
        private string Workspace => runtime.Services.GetRequiredService<IntoChat.OS.Modules.LocalDisk.BrainWorkspaceRoots>().For(new BrainId(Ada));

        public string OwnerFile(string path) => OnDisk(path);

        private string OnDisk(string path) => Path.Combine(Workspace, SharePath.Normalize(path)[(SharePath.Mount.Length + 2)..].Replace('/', Path.DirectorySeparatorChar));

        public async Task<string> ReadAsOwner(string path)
        {
            // A friend's write is a storage operation; it lands shortly after the call returns.
            for (var attempt = 0; attempt < 100 && !File.Exists(OnDisk(path)); attempt++) { await Task.Delay(50, Ct); }
            return await File.ReadAllTextAsync(OnDisk(path), Ct);
        }

        public Task RenameOwnerFolder(string existingName, string newName)
        {
            Directory.Move(Path.Combine(Workspace, existingName), Path.Combine(Workspace, newName));
            return Task.CompletedTask;
        }

        // /work/trip/day1/a.txt = "hello" and /work/private/secret.txt, in Ada's workspace.
        private async Task Seed()
        {
            Directory.CreateDirectory(Path.Combine(Workspace, "trip", "day1"));
            Directory.CreateDirectory(Path.Combine(Workspace, "private"));
            await File.WriteAllTextAsync(Path.Combine(Workspace, "trip", "day1", "a.txt"), "hello", Ct);
            await File.WriteAllTextAsync(Path.Combine(Workspace, "private", "secret.txt"), "secret", Ct);
        }

        public async ValueTask DisposeAsync()
        {
            await runtime.DisposeAsync();
            await fixture.DisposeAsync();
        }
    }

    // Every brain is owned by the account of the same name.
    private sealed class SameNameOwners : IBrainOwners
    {
        public Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default) => Task.FromResult<string?>(brain.Value);
    }

    // Each brain's only connection is its workspace, bound as the kernel binds it.
    private sealed class NoConnections(IServiceProvider services) : ICapabilityConnections
    {
        public Task<IReadOnlyList<BrainConnection>> ListInOrder(BrainId brain, CancellationToken ct = default)
        {
            var key = IntoChat.OS.Kernel.Composition.Capabilities.KernelCapabilityConnections.LocalCloudConnectionKey(brain);
            return Task.FromResult<IReadOnlyList<BrainConnection>>([new BrainConnection(key, "Workspace", true, [Capability.Storage.V1], IntoChat.OS.Kernel.Composition.Capabilities.ConnectionStorage.Root(key))]);
        }

        public Task<TCapability> Bind<TCapability>(BrainId brain, string connectionKey, string callerApp, CancellationToken ct = default)
            where TCapability : class
        {
            var id = IntoChat.OS.Kernel.Composition.Capabilities.KernelCapabilityConnections.LocalCloudId(brain);
            object bound = new IntoChat.OS.Kernel.Composition.Capabilities.ConnectionStorage(
                SiloNeurons.Get<IStorage>(services, id), connectionKey, (IStorageUpload)SiloNeurons.Get(services, typeof(IStorageUpload), id),
                edge: services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>());
            return Task.FromResult((TCapability)bound);
        }

        public Task RequestConnection(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class NoSecrets : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    internal sealed class DoorFixture : BothRuntimesFixture
    {
        public override BrainId Brain { get; } = new(Ada);

        protected override IReadOnlyList<Type> Modules => [.. CatalogFamily.Modules, typeof(AIModule), typeof(FlutterModule), typeof(IdentityModule), typeof(IntoChat.OS.Modules.LocalDisk.CloudModule), typeof(ProberModule)];

        protected override void ConfigureSilo(IServiceCollection services)
        {
            services.Configure<Orleans.Configuration.SiloMessagingOptions>(options => options.ResponseTimeout = TimeSpan.FromMinutes(2));
            services.Configure<Orleans.Configuration.ClientMessagingOptions>(options => options.ResponseTimeout = TimeSpan.FromMinutes(2));
            services.AddSingleton<IBrainOwners, SameNameOwners>();
            DigitalBrain.Invocation.RuntimeProtocol.Register(CodesJson.Default);
            DigitalBrain.Invocation.RuntimeProtocol.Register(ConversationJsonContext.Default);
            services.TryAddSingleton<ICodeBook, CodeBook>();
            // The identity module's unified sealer over custody + read-only legacy brain store keys: the
            // roster asks the identity module for the brain's keys, which are kept sealed.
            services.TryAddSingleton<DigitalBrain.Identity.Local.Custody.IMasterKeyCustody>(
                new DigitalBrain.Identity.Local.Custody.ConfiguredMasterKeyCustody(System.Text.Encoding.UTF8.GetBytes("test-file-shares-door-master-key")));
            services.TryAddSingleton<DigitalBrain.Capabilities.Connections.Sealing.IBrainSecretSealer, DigitalBrain.Identity.Local.Vault.LocalSecretSealer>();
            services.TryAddSingleton<ISecretRedactor, NoSecrets>();
            AppsModule.ConfigureServices(services, new ConfigurationBuilder().Build());
            services.AddJournalPayloads(typeof(IApp).Assembly);
            services.AddJournalPayloads(typeof(AppsModule).Assembly);
            services.AddJournalPayloads(typeof(AIModule).Assembly);
            services.AddJournalPayloads(typeof(IntoChat.OS.Modules.AI.Agents.Context.Signals.ContextUpdated).Assembly);
            services.AddJournalPayloads(typeof(FlutterModule).Assembly);
            services.AddJournalPayloads(typeof(IntoChat.OS.Modules.Flutter.Views.IView).Assembly);
            services.AddJournalPayloads(typeof(DigitalBrain.Signals.Activated).Assembly);
            services.TryAddSingleton<ICapabilityConnections, NoConnections>();
            services.AddTestWorkspace();
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner());
        }
    }
}

[Module("test-prober")]
public sealed class ProberModule : DigitalBrain.Modules.Module
{
    public static ModuleManifest Manifest { get; } = new([], [], [], [], []);
}

[NeuronAlias("test.prober"), DefaultNeuronType("test.prober")]
public interface IProber
{
    Task<byte[]?> ReadThroughRelay(string ownerBrain, string shareId, string path);
    Task<byte[]?> ReadDoorThroughInner(string ownerBrain, string shareId, string path);
    Task<byte[]?> ReadDoor(string ownerBrain, string shareId, string path);
}

// A neuron in the friend's brain that is not a listed screen: what a unit or any other neuron looks like to the relay and the door.
[Neuron("test.prober")]
public sealed class ProberNeuron(IServiceProvider services) : Neuron, IProber
{
    public Task<byte[]?> ReadThroughRelay(string ownerBrain, string shareId, string path)
        => Get<ISharedWithMe>(new NeuronId(Id.Brain, SharedWithMeDefaults.TypeName, SharedWithMeDefaults.KeyPart)).Read(ownerBrain, shareId, path);

    public Task<byte[]?> ReadDoorThroughInner(string ownerBrain, string shareId, string path)
        => Get<IProber>(new NeuronId(Id.Brain, "test.prober", "inner")).ReadDoor(ownerBrain, shareId, path);

    public Task<byte[]?> ReadDoor(string ownerBrain, string shareId, string path)
        => SiloNeurons.Get<IFileShares>(services, FileSharesDefaults.Id(ownerBrain)).Read(shareId, path);
}
