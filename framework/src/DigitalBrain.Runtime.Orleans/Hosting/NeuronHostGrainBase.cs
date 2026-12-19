using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Access;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal abstract partial class NeuronHostGrainBase(NeuronTypeRegistry types, IGrainFactory grains) : Grain, INeuronHost, Synapses.ISynapseHost, IRemindable, IHostTicks
{
    private readonly Dictionary<string, IGrainTimer> _timers = new(StringComparer.Ordinal);
    internal static readonly NeuronBinder Binder = new();

    private readonly Queue<Func<Task>> _deferred = new();
    private Neuron? _neuron;
    private Type? _class;
    private string _key = string.Empty;
    private NeuronId _id;
    private AccessGate _access = null!;
    private ICallerCarrier _callers = null!;
    private Delivery? _delivery;
    private (BrainId Brain, UnitHandle Handle)? _unit;

    internal Neuron? ActiveNeuron => _neuron;

    internal IDisposable EnterReactionCaller() => _callers.Enter(DeliveryCaller.Of(_callers.Current, _id.Brain));

    protected abstract string GrainTypeName { get; }

    internal virtual INeuronStore CreateNeuronStore(
        NeuronId id, NeuronRegistration registration, IBrainJournal journal, ISignalNudge nudge, Func<Stamp> stamp)
        => journal is OrleansBrainJournal orleansJournal
            ? new OrleansNeuronStore(id, registration.StateName, registration.Policy == HostPolicy.Stateless, orleansJournal, nudge, stamp, ((IHostTicks)this).Deactivate)
            : new KernelNeuronStore(new KernelState(id, registration.StateName, registration.Policy == HostPolicy.Stateless, journal, nudge, stamp, ((IHostTicks)this).Deactivate));

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _key = this.GetPrimaryKeyString();
        if (!NeuronId.TryParse(_key, out var id)) { throw new BindingException($"'{_key}' is not a neuron id brain/type/key."); }
        _id = id;
        _access = ServiceProvider.GetService<AccessGate>() ?? new AccessGate(OrleansCallerAmbient.Instance);
        _callers = ServiceProvider.GetService<ICallerCarrier>() ?? OrleansCallerAmbient.Instance;

        var factory = new OrleansNeuronActivationFactory(ServiceProvider, types, grains);
        try
        {
            var activated = await factory.ActivateAsync(
                id, this.GetGrainId(), GrainTypeName, new HostConsumer(this), this, Defer, _callers, CreateNeuronStore, cancellationToken).ConfigureAwait(true);
            _neuron = activated.Neuron;
            _class = activated.NeuronClass;
            _delivery = activated.Delivery;
            _unit = activated.Unit;
            await activated.Delivery.CatchUp().ConfigureAwait(true);
        }
        catch
        {
            ReleaseUnit();
            throw;
        }
    }

    private void ReleaseUnit()
    {
        if (_unit is not { } unit) { return; }
        _unit = null;
        unit.Handle.Dispose();
    }

    public override async Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        try
        {
            if (_neuron is { } neuron)
            {
                var cause = reason.ReasonCode switch
                {
                    DeactivationReasonCode.ActivationIdle => DeactivationCause.Idle,
                    DeactivationReasonCode.ShuttingDown => DeactivationCause.Shutdown,
                    DeactivationReasonCode.ApplicationError or DeactivationReasonCode.ActivationFailed => DeactivationCause.Failed,
                    _ => DeactivationCause.Requested,
                };
                await NeuronAttachment.Deactivate(neuron, cause, cancellationToken).ConfigureAwait(true);
            }
        }
        finally { ReleaseUnit(); }
    }

    public Task<bool> IsInterleaved(RuntimeInvocation call)
    {
        var (neuron, bound) = PrepareFor(call);
        return Task.FromResult(CallPolicy.MayInterleave(neuron.GetType(), bound, call));
    }

    public async Task Admit(NeuronId subscriber, string[] signalAliases)
    {
        ArgumentNullException.ThrowIfNull(signalAliases);
        if (_neuron is not { } neuron) { throw new InvalidOperationException($"The neuron {_key} is not active."); }
        var caller = (RequestContext.Get(HostNeuronContext.CallerKey) as string) ?? _callers.Current?.Via?.ToString() ?? string.Empty;
        if (!string.Equals(caller, subscriber.ToString(), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Admission of {subscriber} was asked by '{caller}', not by the subscriber.");
        }

        var map = ServiceProvider.GetRequiredService<JournalPayloads>().Types;
        IReadOnlyList<Type> signals = [.. signalAliases.Select(alias => map.TryResolve(alias, out var type)
            ? type : throw new ArgumentException($"'{alias}' is not a registered [Signal] alias.", nameof(signalAliases)))];
        await NeuronAttachment.Admit(neuron, new SynapseRequest(subscriber, signals)).ConfigureAwait(true);
    }

    public async Task Nudge(long upTo)
    {
        if (_delivery is { } delivery) { await delivery.Nudged(new Position(upTo)).ConfigureAwait(true); }
    }

    public async Task Offer(NeuronId publisher, JournaledSignalPayload payload, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (_neuron is IEphemeralSink sink)
        {
            var payloads = ServiceProvider.GetRequiredService<JournalPayloads>();
            await sink.Offer(new JournaledSignal(publisher, 0, payloads.DecodeSignal(payload), at, payload.TraceId, payload.CausationId)).ConfigureAwait(true);
        }
    }

    public Task EnsureBrainWide(string[] signalAliases)
    {
        EnsureInstallsCaller();
        return _delivery?.EnsureBrainWide(signalAliases, (ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow(), false) ?? Task.CompletedTask;
    }

    public Task RemoveBrainWide()
    {
        EnsureInstallsCaller();
        return _delivery?.RemoveBrainWide() ?? Task.CompletedTask;
    }

    private void EnsureInstallsCaller()
    {
        if (_neuron is null) { throw new InvalidOperationException($"The neuron {_key} is not active."); }
        var installs = new NeuronId(NeuronId.Parse(_key).Brain, OrleansInstallHooks.InstallsType, "default").ToString();
        var caller = (RequestContext.Get(HostNeuronContext.CallerKey) as string) ?? _callers.Current?.Via?.ToString() ?? string.Empty;
        if (!string.Equals(caller, installs, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"The brain-wide synapse of {_key} was asked by '{caller}', not by {installs}.");
        }
    }

    public Task CatchUp() => _delivery?.CatchUp() ?? Task.CompletedTask;

    public Task ReceiveReminder(string reminderName, TickStatus status) => Tick(reminderName, CancellationToken.None);

    void IHostTicks.StartTimer(string name, TimeSpan due, TimeSpan? period, bool keepAlive)
    {
        if (_timers.Remove(name, out var existing)) { existing.Dispose(); }
        _timers[name] = this.RegisterGrainTimer(static (state, ct) => state.Grain.Tick(state.Name, ct), (Grain: this, Name: name),
            new GrainTimerCreationOptions(due, period ?? Timeout.InfiniteTimeSpan) { Interleave = false, KeepAlive = keepAlive });
        if (keepAlive) { this.DelayDeactivation(due + TimeSpan.FromSeconds(5)); }
    }

    void IHostTicks.Deactivate() => this.DeactivateOnIdle();

    void IHostTicks.StopTimer(string name)
    {
        if (_timers.Remove(name, out var existing)) { existing.Dispose(); }
    }

    async Task IHostTicks.StartReminder(string name, TimeSpan due, TimeSpan period)
        => _ = await this.RegisterOrUpdateReminder(name, due, period).ConfigureAwait(true);

    async Task IHostTicks.StopReminder(string name)
    {
        if (await this.GetReminder(name).ConfigureAwait(true) is { } reminder) { await this.UnregisterReminder(reminder).ConfigureAwait(true); }
    }

    async Task<IReadOnlyList<string>> IHostTicks.ReminderNames()
        => [.. (await this.GetReminders().ConfigureAwait(true)).Select(reminder => reminder.ReminderName)];

    private async Task Tick(string name, CancellationToken cancellationToken)
    {
        if (_neuron is not { } neuron) { return; }
        using var running = _callers.Enter(Caller.OfScheduler(_id.Brain));
        try { await NeuronAttachment.Remind(neuron, name, cancellationToken).ConfigureAwait(true); }
        finally { await Drain().ConfigureAwait(true); }
    }

    internal static Type? ContractOf(Type neuronClass, string contract) => CallPolicy.FindContract((neuronClass, contract));
    internal static CallDescriptor Bind(Type neuronClass, RuntimeInvocation call) => CallPolicy.Bind(Binder, neuronClass, call);

    [LoggerMessage(EventId = 4130, Level = LogLevel.Error, Message = "State conflict in {Neuron} invoking {Contract}.{Method}. Stack: {Stack}")]
    private static partial void LogStateConflict(ILogger logger, string neuron, string contract, string method, string stack);
}
