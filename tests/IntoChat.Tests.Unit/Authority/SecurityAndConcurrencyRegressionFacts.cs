using System.Reflection;
using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.BrainHost.Kernel;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Host.Client;
using IntoChat.Host.Persistence;
using IntoChat.Host.Runtime;
using IntoChat.Host.Vault;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Flutter;
using IntoChat.Modules.Flutter.Views;
using IntoChat.Modules.Identity.Authority;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Tests.Unit.Authority;

public sealed class SecurityAndConcurrencyRegressionFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AccessGate_DeniesAppAndAgentForInternalContracts_EvenWhenInsideIsTrue()
    {
        var brain = new BrainId("brain-internal-probe");
        var person = new Actor.Person("alice", "acc-1");
        var edge = CallerAuthority.CreateInternal();
        var relay = new NeuronId(brain, "apps", "brain-internal-probe/apps/relay");
        var exportMethod = typeof(IConnection).GetMethod(nameof(IConnection.ExportFor))!;
        var call = new CallDescriptor(exportMethod.Name, 1, exportMethod.ReturnType, static (_, _) => Task.FromResult<object?>(null))
        {
            Contract = typeof(IConnection),
            Method = exportMethod,
            Access = OperationAccess.Internal,
        };

        var target = new NeuronId(brain, "connection", "github/personal");
        var member = new Member
        {
            PrincipalId = "alice",
            AccountId = "acc-1",
            BrainId = brain.Value,
            Role = MemberRole.Owner,
            DisplayName = "Alice",
        };
        var appGrant = Grant.Tuple(
            $"brain:{brain.Value}",
            AppPrincipal.Id("my-app"),
            $"{target.Type}/{target.Brain.Value}/{target.Key}",
            GrantRelations.Run);

        var hoppedAgent = edge.Agent(person, brain, "conv-1").Hop(via: relay, inside: true, from: relay, fromClass: null);
        var agentGate = new AccessGate(new FixedAmbient(hoppedAgent), new DecisionGrantStore(member, [appGrant]));
        _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => agentGate.Admit(target, call, Ct).AsTask());

        var hoppedApp = edge.App("my-app", person, brain).Hop(via: relay, inside: true, from: relay, fromClass: null);
        var appGate = new AccessGate(new FixedAmbient(hoppedApp), new DecisionGrantStore(member, [appGrant]));
        _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => appGate.Admit(target, call, Ct).AsTask());
    }

    [Fact]
    public async Task OsKernel_State_DeniesAgentAndAppPrincipalReadingVaultState()
    {
        var edge = CallerAuthority.CreateInternal();
        var brain = new BrainId("brain-state-probe");
        var vaultId = new NeuronId(brain, IVault.Type, brain.Value);
        var grains = FakeStateGrainFactory.Create("""{"owner":"brain-state-probe","wrappedOwnerKey":"secret"}""");
        var ambient = new FixedAmbient(null);
        var kernel = new OsKernel(grains, callers: ambient, edge: edge);

        ambient.Set(edge.Agent(new Actor.Person("alice", "acc-1"), brain, "mcp"));
        _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => kernel.State(vaultId, Ct));

        ambient.Set(edge.Person("app:evil", "acc-1", brain));
        _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => kernel.State(vaultId, Ct));
    }

    [Fact]
    public async Task AppSandboxDeployer_EnsureAppViewGrantAsync_DoesNotEscalateAppCaller_AndGrantsPublishCallerKey()
    {
        var brain = new BrainId("brain-view-grant");
        var alice = new Actor.Person("alice", "acc-1");
        var edge = CallerAuthority.CreateInternal(OrleansCallerAmbient.Instance);
        var identity = new RecordingIdentityClient("alice", "acc-1", brain.Value);
        await using var services = new ServiceCollection()
            .AddSingleton(edge)
            .AddSingleton<ICallerAmbient>(OrleansCallerAmbient.Instance)
            .AddSingleton<IIdentityClient>(identity)
            .AddSingleton<IIdentity>(identity)
            .BuildServiceProvider();

        var deployer = new AppSandboxDeployer(
            services,
            NullLogger<AppNeuron>.Instance,
            TimeProvider.System,
            static () => new AppState(),
            static () => "notes",
            () => brain.Value,
            () => $"{brain.Value}/apps/notes",
            static () => false);

        using (edge.Enter(edge.App("evil-app", alice, brain)))
        {
            await deployer.EnsureAppViewGrantAsync(Ct);
        }

        Assert.Equal(0, identity.GrantCalls);

        using (edge.Enter(edge.Person("alice", "acc-1", brain)))
        {
            await deployer.EnsureAppViewGrantAsync(Ct);
        }

        Assert.Equal(1, identity.GrantCalls);
        var granted = Assert.Single(identity.Grants);
        var publishCaller = edge.App($"{brain.Value}/apps/notes", alice, brain);
        var viewTarget = $"{UIVocabulary.ViewType}/{brain.Value}/apps/notes/view";
        var decision = BrainAuthorityDecisions.EvaluateGrants(
            publishCaller,
            new CallRequest
            {
                TargetNeuron = viewTarget,
                Operation = "IntoChat.Modules.Flutter.Views.IView.Publish",
                TargetScope = brain.Value,
                EnforceTarget = true,
            },
            member: null,
            grants: [granted]);

        Assert.True(decision.Allowed);
    }

    [Fact]
    public void ViewNeuron_Writes_DeniesCrossAppAndAppPrincipalCallers()
    {
        var brain = new BrainId("brain-view-isolation");
        var otherBrain = new BrainId("brain-foreign");
        var alice = new Actor.Person("alice", "acc-1");
        var edge = CallerAuthority.CreateInternal();

        var appA = edge.App("appA", alice, brain);
        Assert.False(ViewNeuron.Writes(appA, $"{brain.Value}/apps/appB/view"));
        Assert.False(ViewNeuron.Writes(appA, $"{otherBrain.Value}/apps/appA/view"));

        var appPrincipalAsPerson = edge.Person("app:appA", "acc-1", brain);
        Assert.False(ViewNeuron.Writes(appPrincipalAsPerson, $"{brain.Value}/apps/appB/view"));
    }

    [Fact]
    public async Task HostWireRegistry_EnqueueDispatch_DoesNotLeakActiveTurnState()
    {
        var registry = new HostWireRegistry();
        bool? observedInDispatch = null;

        using (HostWireRegistry.EnterTurn())
        {
            Assert.True(HostWireRegistry.IsInActiveTurn);
            registry.EnqueueDispatch(() =>
            {
                observedInDispatch = HostWireRegistry.IsInActiveTurn;
                return Task.CompletedTask;
            });
        }

        await registry.DrainAllAsync(Ct);
        Assert.False(observedInDispatch);
    }

    [Fact]
    public async Task LazyInitializedBrain_RespectsCancellationAndDisposesInFlightBrain()
    {
        var proxies = new DummyProxies();

        var neverCompletes = new TaskCompletionSource<IBrain>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lazyCancel = new LazyInitializedBrain(new BrainId("b-cancel"), () => new ValueTask<IBrain>(neverCompletes.Task), proxies);
        using var cts = new CancellationTokenSource(100);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lazyCancel.GetSynapsesAsync(cts.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(2), Ct));

        var openGate = new TaskCompletionSource<IBrain>(TaskCreationOptions.RunContinuationsAsynchronously);
        var innerBrain = new TrackingDisposableBrain(new BrainId("b-dispose"));
        var lazyDispose = new LazyInitializedBrain(new BrainId("b-dispose"), () => new ValueTask<IBrain>(openGate.Task), proxies);
        var pending = lazyDispose.GetSynapsesAsync(Ct).AsTask();
        await lazyDispose.DisposeAsync();
        openGate.SetResult(innerBrain);
        try { _ = await pending; } catch (ObjectDisposedException) { }

        Assert.True(innerBrain.Disposed);
    }

    [Fact]
    public async Task DefaultBrainTopologyInitializer_SyncReentryDoesNotThrowLazyValueFactoryPoisonException()
    {
        var catalog = new OsNeuronTypeCatalog();
        catalog.RegisterNeuron(ChatDefaults.ShelfNeuronType, typeof(ProbeShelfNeuron));
        await using var services = new ServiceCollection()
            .AddSingleton<INeuronProxies>(new DummyProxies())
            .AddSingleton(new InMemoryNeuronStateStore())
            .AddSingleton<INeuronTurnDispatcher>(new OsNeuronTurnDispatcher())
            .BuildServiceProvider();
        var init = new DefaultBrainTopologyInitializer(catalog, services);
        var brainId = new BrainId("reentry-brain");
        var fakeBrain = new ReentrantFakeBrain(brainId, () => init.EnsureOrleansWiredAsync(new ReentrantFakeBrain(brainId, static () => Task.CompletedTask), Ct).AsTask());

        using var cts = new CancellationTokenSource(500);
        var ex = await Record.ExceptionAsync(() => init.EnsureOrleansWiredAsync(fakeBrain, cts.Token).AsTask());
        Assert.IsNotType<InvalidOperationException>(ex);
    }

    private sealed class FixedAmbient(Caller? initial) : ICallerAmbient
    {
        private Caller? _current = initial;
        public Caller? Current => _current;
        public void Set(Caller? caller) => _current = caller;
    }

    private sealed class DecisionGrantStore(Member member, Grant[] grants) : IAppGrantStore
    {
        public ValueTask<bool> IsAllowedAsync(Caller caller, NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
        {
            var req = new CallRequest
            {
                TargetNeuron = $"{target.Type}/{target.Brain.Value}/{target.Key}",
                Operation = $"{NeuronProxy.ContractName(call.Contract)}.{call.Method}",
                TargetScope = target.Brain.Value,
                EnforceTarget = true,
            };
            return ValueTask.FromResult(BrainAuthorityDecisions.EvaluateGrants(caller, req, member, grants).Allowed);
        }
    }

    private class FakeStateGrainFactory : DispatchProxy
    {
        private FakeStateGrain _grain = null!;

        public static IGrainFactory Create(string payloadJson)
        {
            var proxy = Create<IGrainFactory, FakeStateGrainFactory>();
            ((FakeStateGrainFactory)(object)proxy)._grain = new FakeStateGrain(payloadJson);
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "GetGrain"
                && (targetMethod.ReturnType == typeof(INeuronPersistentStateGrain)
                    || (targetMethod.IsGenericMethodDefinition && targetMethod.GetGenericArguments().Length == 1)))
            {
                return _grain;
            }

            throw new NotSupportedException($"Unexpected IGrainFactory call: {targetMethod}");
        }
    }

    private sealed class FakeStateGrain(string payloadJson) : INeuronPersistentStateGrain
    {
        public Task<PersistedNeuronStateEnvelope?> ReadAsync()
            => Task.FromResult<PersistedNeuronStateEnvelope?>(new PersistedNeuronStateEnvelope
            {
                JsonPayload = payloadJson,
                StateTypeName = "v1",
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

        public Task WriteAsync(PersistedNeuronStateEnvelope envelope) => Task.CompletedTask;
        public Task ClearAsync() => Task.CompletedTask;
    }

    private sealed class RecordingIdentityClient(string ownerPrincipal, string accountId, string brainId) : IIdentityClient, IIdentity
    {
        public int GrantCalls { get; private set; }
        public List<Grant> Grants { get; } = [];

        public Task<Account?> OwnerOfBrain(string b) => Task.FromResult<Account?>(b == brainId
            ? new Account { AccountId = accountId, OwnerPrincipalId = ownerPrincipal, Name = ownerPrincipal }
            : null);

        public Task<Grant> GrantAsOwner(string b, Grant grant)
        {
            GrantCalls++;
            Grants.Add(grant);
            return Task.FromResult(grant);
        }

        public Task<Account?> ReadAccount(string id) => Task.FromResult<Account?>(null);
        public Task EnsureAccount(Account account) => Task.CompletedTask;
        public Task<BrainProvision> CreateBrain(string a, string p, string o, string d, BrainKind k) => throw new NotSupportedException();
        public Task<BrainProvision> EnsureBrain(Member owner) => throw new NotSupportedException();
        public Task<BrainProvision> ProvisionOwner(Member owner) => throw new NotSupportedException();
        public Task<bool> IsRegistered(string p) => Task.FromResult(true);
        public Task<BrainProvision> RegisterPrincipal(string p, string d) => throw new NotSupportedException();
        public Task<BrainProvision?> CompleteRegistration(string p) => Task.FromResult<BrainProvision?>(null);
        public Task<BrainEntry[]> BrainsOf(string p) => Task.FromResult<BrainEntry[]>([]);
        public Task<BrainKind> KindOf(string b) => Task.FromResult(BrainKind.Personal);
        public Task<bool> BrainExists(string b) => Task.FromResult(true);
        public Task<Member?> Membership(string b, string p) => Task.FromResult<Member?>(null);
        public Task<Member?> EnsureMember(Member member) => Task.FromResult<Member?>(member);
        public Task RemoveMember(string b, string a) => Task.CompletedTask;
        public Task RemovePrincipalMember(string b, string p) => Task.CompletedTask;
        public Task<CallDecision?> Authorize(Caller? caller, CallRequest request) => Task.FromResult<CallDecision?>(CallDecision.Allow());
        public Task<Grant[]> ListGrants(string b) => Task.FromResult<Grant[]>([]);
        public Task RevokeAsOwner(string b, string g) => Task.CompletedTask;
        Task<IReadOnlyList<BrainEntry>> IIdentity.BrainsOf(string principalId, CancellationToken ct) => Task.FromResult<IReadOnlyList<BrainEntry>>([]);
        Task<Account?> IIdentity.ReadAccount(string accountId, CancellationToken ct) => Task.FromResult<Account?>(null);
        Task<Account?> IIdentity.OwnerOfBrain(string b, CancellationToken ct) => OwnerOfBrain(b);
        Task IIdentity.EnsureAccount(Account account, CancellationToken ct) => Task.CompletedTask;
        Task<BrainProvision> IIdentity.CreateBrain(string a, string p, string o, string d, BrainKind k, CancellationToken ct) => throw new NotSupportedException();
        Task<BrainProvision> IIdentity.EnsureBrain(Member owner, CancellationToken ct) => throw new NotSupportedException();
        Task<BrainProvision> IIdentity.ProvisionOwner(Member owner, CancellationToken ct) => throw new NotSupportedException();
        Task<bool> IIdentity.IsRegistered(string p, CancellationToken ct) => Task.FromResult(true);
        Task<BrainProvision> IIdentity.RegisterPrincipal(string p, string d, CancellationToken ct) => throw new NotSupportedException();
        Task<BrainProvision?> IIdentity.CompleteRegistration(string p, CancellationToken ct) => Task.FromResult<BrainProvision?>(null);
        Task<BrainKind> IIdentity.KindOf(string b, CancellationToken ct) => Task.FromResult(BrainKind.Personal);
        Task<bool> IIdentity.BrainExists(string b, CancellationToken ct) => Task.FromResult(true);
        Task<Member?> IIdentity.Membership(string b, string p, CancellationToken ct) => Task.FromResult<Member?>(null);
        Task<Member?> IIdentity.EnsureMember(Member m, CancellationToken ct) => Task.FromResult<Member?>(m);
        Task IIdentity.RemoveMember(string b, string a, CancellationToken ct) => Task.CompletedTask;
        Task IIdentity.RemovePrincipalMember(string b, string p, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class ProbeShelfNeuron : Neuron { }

    private sealed class ReentrantFakeBrain(BrainId id, Func<Task> onMount) : IBrain
    {
        public BrainId Id => id;
        public ValueTask MountAsync(INeuron neuron, CancellationToken ct = default) => new(onMount());
        public ValueTask UnmountAsync(NeuronId target, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<ISynapse>>([]);
        public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default) => ValueTask.FromResult(CauseId.New());
        public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal => throw new NotSupportedException();
        public async IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, [EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>([EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal { await Task.CompletedTask; yield break; }
        public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal { await Task.CompletedTask; yield break; }
        public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(INeuron source, [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal { await Task.CompletedTask; yield break; }
        public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class TrackingDisposableBrain(BrainId id) : IBrain
    {
        public bool Disposed { get; private set; }
        public BrainId Id => id;
        public ValueTask MountAsync(INeuron neuron, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask UnmountAsync(NeuronId target, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<ISynapse>>([]);
        public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default) => ValueTask.FromResult(CauseId.New());
        public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal => throw new NotSupportedException();
        public async IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, [EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>([EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal { await Task.CompletedTask; yield break; }
        public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal { await Task.CompletedTask; yield break; }
        public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(INeuron source, [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal { await Task.CompletedTask; yield break; }
        public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    private sealed class DummyProxies : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => throw new NotSupportedException();
    }
}
