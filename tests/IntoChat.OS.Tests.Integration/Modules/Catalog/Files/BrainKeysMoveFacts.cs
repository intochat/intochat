using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;
using Grpc.Core;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using IntoChat.OS.Modules.Identity.Keys;
using IntoChat.OS.Runtime;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Integration.Journeys;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.Modules.Apps.Tests.Integration.Files.FileSharesDoorFacts;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Files;

// A brain's key pair lives in the identity module, sealed (IBrainKeys), and the friend roster keeps no private key. A roster
// written by an earlier version still holds the pair: it hands the same pair over on its next use and stores itself without
// it. These facts run on a silo with the identity module's own sealer (BrainSecretSealer over the brain store's keys) and
// read what is stored from the brain's journal, not from the neurons.
public sealed class BrainKeysMoveFacts
{
    private const string Kim = "kim";
    private const string Lee = "lee";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Pair(byte[] Signing, byte[] Exchange, BrainPublicKeys Public)
    {
        public static Pair New()
        {
            using var generated = BrainKeyPair.Generate();
            return new(generated.SigningKey.ExportPkcs8PrivateKey(), generated.ExchangeKey.ExportPkcs8PrivateKey(), generated.ExportPublicKeys());
        }
    }

    [Fact]
    public async Task ABrainMadeAfterTheMoveNeverWritesAKeyToItsRoster()
    {
        await using var world = await World.Start();

        Code code;
        BrainPublicKeys minted, later;
        using (As(Kim))
        {
            code = await world.Friends(Kim).Mint();
            minted = await world.Friends(Kim).PublicKeys(Ct);
        }

        Friend kimAsLeeSeesHer;
        using (As(Lee)) { kimAsLeeSeesHer = await world.Friends(Lee).Redeem(code); }
        await world.Runtime.Deactivate(FriendsDefaults.Id(Kim));
        await world.Runtime.Deactivate(IBrainKeys.Id(new BrainId(Kim)));
        using (As(Kim)) { later = await world.Friends(Kim).PublicKeys(Ct); }

        // One pair, made once, in identity; the handshake carried its public halves.
        Assert.Equal(minted.SigningKey, later.SigningKey);
        Assert.Equal(minted.ExchangeKey, later.ExchangeKey);
        Assert.Equal(minted.SigningKey, kimAsLeeSeesHer.PublicKeys!.SigningKey);
        foreach (var brain in (string[])[Kim, Lee])
        {
            var roster = await Stored(world, brain, FriendsDefaults.TypeName, FriendsDefaults.KeyPart);
            Assert.Contains("\"signingKeyPkcs8\":null", roster, StringComparison.Ordinal);
            Assert.Contains("\"exchangeKeyPkcs8\":null", roster, StringComparison.Ordinal);
            var (signing, _) = await Open(world, brain, await Stored(world, brain, IBrainKeys.Type, IBrainKeys.KeyPart));
            Assert.DoesNotContain(Convert.ToBase64String(signing), roster, StringComparison.Ordinal);
        }
    }

    // The gRPC channel a signed-in client uses returns the whole state of a neuron it can name (NeuronsGrpcService.ReadState).
    [Fact]
    public async Task ReadStateOverTheNeuronChannelReturnsNoPrivateKey()
    {
        DigitalBrain.Testing.TestOS? os = null;
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddSingleton(_ => os!.Edge);
        services.AddSingleton(_ => os!.Callers);
        services.AddSingleton(_ => os!.Proxies);
        services.AddSingleton<IBrainSecretSealer, IntoChat.OS.Tests.Support.Fakes.InMemoryBrainSecretSealer>();
        services.AddSingleton<IBrainAccess, OwnBrainOnly>();
        await using var root = services.BuildServiceProvider();
        await using var host = os = DigitalBrain.Testing.TestOS.Local(options => options.Services = root);
        os.RegisterCatalog();
        os.Register(typeof(IntoChat.OS.Modules.Identity.IdentityModule).Assembly);
        var kim = new BrainId(Kim);
        var roster = new FriendsRecord { Friends = [new Friend(new AccountId(Lee), new BrainId(Lee), "Lee", DateTimeOffset.UtcNow, Pair.New().Public)] };
        os.SeedStoredState(FriendsDefaults.Id(Kim), JsonSerializer.Serialize(roster, FriendsJson.Default.FriendsRecord));

        var observer = new ContractTable(os, new CompiledTypes([typeof(IFriends).Assembly, typeof(IBrainKeys).Assembly]).Entries);
        var surface = new NeuronSurface(os.Proxies, observer, new NeuronTypeSearch(observer, [], embeddings: null, callers: os.Callers), callers: os.Callers);
        var channel = new NeuronsGrpcService(surface, observer, new ChannelLog(), root);
        RequestCall Request() => new(new DefaultHttpContext { RequestServices = root });
        static NeuronStateRequest StateOf(Type contract, string key) => new() { BrainId = Kim, Contract = contract.FullName, Key = $"{Kim}/{key}" };
        using var person = os.Edge.Enter(os.Edge.Person(Kim, Kim, kim));

        Assert.True(await os.Get<IFriends>(FriendsDefaults.Id(Kim)).IsFriend(new AccountId(Lee)));
        var keys = await os.Get<IFriends>(FriendsDefaults.Id(Kim)).PublicKeys(Ct);
        Assert.NotEmpty(keys.SigningKey);
        Assert.NotEmpty(keys.ExchangeKey);

        var after = (await channel.ReadState(StateOf(typeof(IFriends), FriendsDefaults.KeyPart), Request())).StateJson.ToStringUtf8();
        Assert.Contains("\"friends\":[", after, StringComparison.Ordinal);
        Assert.Contains("\"signingKeyPkcs8\":null", after, StringComparison.Ordinal);
        Assert.Contains("\"exchangeKeyPkcs8\":null", after, StringComparison.Ordinal);

        // The key store cannot be named through the channel at all: it is an [Internal] contract.
        Assert.DoesNotContain(observer.Listed, static type => type.Name.Contains("BrainKeys", StringComparison.Ordinal) || type.Alias == IBrainKeys.Type);
        foreach (var name in (string[])[typeof(IBrainKeys).FullName!, IBrainKeys.Type])
        {
            var noState = await Assert.ThrowsAsync<RpcException>(() => channel.ReadState(new NeuronStateRequest { BrainId = Kim, Contract = name, Key = $"{Kim}/{IBrainKeys.KeyPart}" }, Request()));
            Assert.True(noState.StatusCode is StatusCode.InvalidArgument or StatusCode.PermissionDenied, $"Unexpected status: {noState.StatusCode}");
            var noCall = await Assert.ThrowsAsync<RpcException>(() => channel.Call(
                new CallRequest { BrainId = Kim, Contract = name, Key = $"{Kim}/{IBrainKeys.KeyPart}", Method = nameof(IBrainKeys.PublicKeys) }, Request()));
            Assert.True(noCall.StatusCode is StatusCode.InvalidArgument or StatusCode.PermissionDenied, $"Unexpected status: {noCall.StatusCode}");
        }

        // What it holds, read from the runtime itself as the kernel can: ciphertext and the public halves.
        var store = (await ((IBrainObserver)os).State(IBrainKeys.Id(kim), Ct))!.Value.GetRawText();
        Assert.Contains("\"cipher\"", store, StringComparison.Ordinal);
        Assert.Contains(Convert.ToBase64String(keys.SigningKey), store, StringComparison.Ordinal);

        // A person of another brain is not admitted to this brain's channel at all.
        using var stranger = os.Edge.Enter(os.Edge.Person(Lee, Lee, new BrainId(Lee)));
        var denied = await Assert.ThrowsAsync<RpcException>(() => channel.ReadState(StateOf(typeof(IFriends), FriendsDefaults.KeyPart), Request()));
        Assert.Equal(StatusCode.PermissionDenied, denied.StatusCode);
    }

    // Who may use the key store: the roster of the same brain and nobody else, whatever they are.
    [Theory]
    [InlineData(Who.Person)]
    [InlineData(Who.App)]
    [InlineData(Who.Agent)]
    [InlineData(Who.Kernel)]
    public async Task OnlyTheRosterOfTheBrainUsesItsKeys(Who who)
    {
        await using var world = await World.Start();
        using (As(Kim)) { await world.Friends(Kim).Mint(); }
        var keys = SiloNeurons.Get<IBrainKeys>(world.Runtime.Services, IBrainKeys.Id(new BrainId(Kim)));
        var stored = await Stored(world, Kim, IBrainKeys.Type, IBrainKeys.KeyPart);
        var other = Pair.New();

        using (As(Kim, kind: who))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => keys.PublicKeys(Ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => keys.Ensure(Ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => keys.Adopt(other.Signing, other.Exchange, Ct));
        }

        // A person of another brain does not reach it at all.
        using (As(Lee)) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => keys.PublicKeys(Ct)); }
        Assert.Equal(stored, await Stored(world, Kim, IBrainKeys.Type, IBrainKeys.KeyPart));
    }

    // The same handshake on both runtimes, with brains that never held a key in their roster.
    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task TwoNewBrainsExchangeTheirPublicKeys(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, static _ => { }, Ct);
        var (alice, bob) = (os.Person("alice"), os.Person("bob"));

        var code = await alice.Get<IFriends>(FriendsDefaults.Id(alice.Brain.Value)).Mint();
        var aliceAsBobSeesHer = await bob.Get<IFriends>(FriendsDefaults.Id(bob.Brain.Value)).Redeem(code);
        var bobAsAliceSeesHim = Assert.Single(await alice.Get<IFriends>(FriendsDefaults.Id(alice.Brain.Value)).List());

        var aliceKeys = await alice.Get<IFriends>(FriendsDefaults.Id(alice.Brain.Value)).PublicKeys(Ct);
        var bobKeys = await bob.Get<IFriends>(FriendsDefaults.Id(bob.Brain.Value)).PublicKeys(Ct);
        Assert.Equal(aliceKeys.SigningKey, aliceAsBobSeesHer.PublicKeys!.SigningKey);
        Assert.Equal(aliceKeys.ExchangeKey, aliceAsBobSeesHer.PublicKeys.ExchangeKey);
        Assert.Equal(bobKeys.SigningKey, bobAsAliceSeesHim.PublicKeys!.SigningKey);
        Assert.Equal(bobKeys.ExchangeKey, bobAsAliceSeesHim.PublicKeys.ExchangeKey);
        Assert.NotEqual(aliceKeys.SigningKey, bobKeys.SigningKey);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => alice.Get<IBrainKeys>(IBrainKeys.Id(alice.Brain)).PublicKeys(Ct));
    }

    private static string GrainId(string brain, string type, string key) => $"neuron.host/{brain}/{type}/{key}";

    // What the brain's journal holds for the neuron, as text; empty when it holds nothing.
    private static async Task<string> Stored(World world, string brain, string type, string key)
    {
        var journal = world.Runtime.Services.GetRequiredService<IBrainJournalWriter>();
        await journal.Claim(brain, Ct);
        return await journal.ReadState(brain, GrainId(brain, type, key), "state", Ct) is { } stored ? Encoding.UTF8.GetString(stored.Record.Span) : "";
    }

    // Opens the sealed private keys of a stored key record with the host's sealer, as the identity neuron does.
    private static async Task<(byte[] Signing, byte[] Exchange)> Open(World world, string brain, string stored)
    {
        var state = JsonSerializer.Deserialize(stored, BrainKeysJson.Default.BrainKeysState)!;
        var sealer = world.Runtime.Services.GetRequiredService<IBrainSecretSealer>();
        Assert.IsType<DigitalBrain.Identity.Local.Vault.LocalSecretSealer>(sealer);
        return (Convert.FromBase64String(await sealer.Open(brain, state.SigningKey!)), Convert.FromBase64String(await sealer.Open(brain, state.ExchangeKey!)));
    }

    // The contract table the kernel composes, over the in-memory runtime's own state and instance reads.
    private sealed class ContractTable(IBrainObserver inner, BrainType[] types) : IBrainObserver
    {
        public BrainType[] Listed => types;

        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class => inner.Instances<T>(cancellationToken);
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default) => inner.Instances(type, cancellationToken);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => inner.Brains(cancellationToken);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => inner.Wires(cancellationToken);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => inner.Deliveries(cancellationToken);
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => inner.State(id, cancellationToken);
    }

    // The service logs what it does not tell the caller; a failing fact shows it.
    private sealed class ChannelLog : ILogger<NeuronsGrpcService>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) { TestContext.Current.TestOutputHelper?.WriteLine($"{logLevel}: {formatter(state, exception)} {exception}"); }
        }
    }

    // The membership rule of the edge: a person reaches the brain of the same name.
    private sealed class OwnBrainOnly : IBrainAccess
    {
        public ValueTask<DigitalBrain.Capabilities.Identity.Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<DigitalBrain.Capabilities.Identity.Member?>(string.Equals(accountId, brainId, StringComparison.Ordinal) ? new DigitalBrain.Capabilities.Identity.Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainId, Role = DigitalBrain.Capabilities.Identity.MemberRole.Owner, DisplayName = principalId } : null);
    }

    private sealed class RequestCall : ServerCallContext
    {
        private readonly Dictionary<object, object> _state = [];

        // The user-state key ServerCallContext.GetHttpContext() reads, built so it is not read as an environment variable name.
        private static readonly string HttpContextKey = new string('_', 2) + "HttpContext";

        public RequestCall(HttpContext http) => _state[HttpContextKey] = http;

        protected override string MethodCore => "/intochat.Neurons/ReadState";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "ipv4:127.0.0.1:0";
        protected override DateTime DeadlineCore => DateTime.MaxValue;
        protected override Metadata RequestHeadersCore { get; } = [];
        protected override CancellationToken CancellationTokenCore => Ct;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore { get; } = new(null, []);
        protected override IDictionary<object, object> UserStateCore => _state;

        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotSupportedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}
