using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Rules;
using DigitalBrain.Runtime.Orleans.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;

namespace DigitalBrain.Runtime.Orleans.Hosting;

/// <summary>
/// What the three host grains share: parse the key <c>brain/type/key</c>, resolve the plain class, build and attach it, then
/// dispatch each <see cref="RuntimeInvocation"/> through the one <see cref="NeuronBinder"/>. The invocation's Behavior is ignored:
/// provenance comes from RequestContext, stamped by <see cref="OrleansInvocationSink"/>.
/// </summary>
internal abstract partial class NeuronHostGrainBase(NeuronTypeRegistry types, IGrainFactory grains) : Grain, INeuronHost, Synapses.ISynapseHost, IRemindable, IHostTicks
{
    private readonly Dictionary<string, IGrainTimer> _timers = new(StringComparer.Ordinal);
    /// <summary>The binder every host grain dispatches through; its cache also serves scheduling policy checks.</summary>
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

    // A reaction is the brain's own work: it runs as the caller that carried the delivery when that caller is of this brain, and
    // as the brain's scheduler otherwise (DeliveryCaller), so neuron code never sees a missing caller. A catch-up on activation
    // runs under whatever message woke the grain, and a reminder tick carries none.
    internal IDisposable EnterReactionCaller() => _callers.Enter(DeliveryCaller.Of(_callers.Current, _id.Brain));

    /// <summary>The host grain type this class implements.</summary>
    protected abstract string GrainTypeName { get; }

    internal virtual INeuronStore CreateNeuronStore(
        NeuronId id,
        NeuronRegistration registration,
        IBrainJournal journal,
        ISignalNudge nudge,
        Func<Stamp> stamp)
        => journal is OrleansBrainJournal orleansJournal
            ? new OrleansNeuronStore(
                id,
                registration.StateName,
                registration.Policy == HostPolicy.Stateless,
                orleansJournal,
                nudge,
                stamp,
                ((IHostTicks)this).Deactivate)
            : new KernelNeuronStore(new KernelState(
                id,
                registration.StateName,
                registration.Policy == HostPolicy.Stateless,
                journal,
                nudge,
                stamp,
                ((IHostTicks)this).Deactivate));

    /// <inheritdoc />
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
                id,
                this.GetGrainId(),
                GrainTypeName,
                new HostConsumer(this),
                this,
                Defer,
                _callers,
                CreateNeuronStore,
                cancellationToken).ConfigureAwait(true);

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
        if (_unit is { } unit)
        {
            _unit = null;
            unit.Handle.Dispose();
        }
    }

    /// <inheritdoc />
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
        finally
        {
            ReleaseUnit();
        }
    }

    public Task<bool> IsInterleaved(RuntimeInvocation call)
    {
        var (neuron, bound) = PrepareFor(call);
        return Task.FromResult(CallPolicy.MayInterleave(neuron.GetType(), bound, call));
    }

    // The stamped caller when it acts in another brain and is not the kernel; null for this brain's own callers and
    // for an unstamped call, which the access gate refuses.
    private Caller? ForeignCaller()
        => _callers.Current is { } caller
            && !string.Equals(caller.Brain.Value, _id.Brain.Value, StringComparison.Ordinal)
            && !_id.Brain.IsSystem
            && caller.Actor is not Actor.Kernel
                ? caller
                : null;

    // Binds the call and applies the cross-brain wall. A caller of another brain learns nothing from a call that does
    // not bind: it gets the same refusal as for an operation that exists and is closed to it.
    private (Neuron Neuron, CallDescriptor Call) PrepareFor(RuntimeInvocation call)
    {
        Neuron neuron;
        CallDescriptor bound;
        try { (neuron, bound) = Prepare(call); }
        catch (BindingException) when (ForeignCaller() is { } foreign)
        {
            throw DigitalBrainCallFilter.Violation(foreign.Brain.Value, _id.Brain.Value);
        }

        _access.EnsureCrossBrainWall(_id, bound);
        return (neuron, bound);
    }

    private async ValueTask<(Neuron Neuron, CallDescriptor Call, Caller As)> Admitted(RuntimeInvocation call, CancellationToken cancellationToken = default)
    {
        var (neuron, bound) = PrepareFor(call);
        var caller = await _access.Admit(_id, bound, cancellationToken).ConfigureAwait(true);
        return (neuron, bound, caller);
    }

    /// <inheritdoc />
    public async Task<JsonElement?> Invoke(RuntimeInvocation call, CancellationToken cancellationToken = default)
    {
        Neuron neuron;
        CallDescriptor bound;
        Caller caller;
        try
        {
            (neuron, bound, caller) = await Admitted(call, cancellationToken).ConfigureAwait(true);
        }
        catch (UnauthorizedAccessException denied)
        {
            return OutcomeEnvelope("AccessDenied", denied.Message);
        }
        catch (OperationCanceledException canceled)
        {
            return OutcomeEnvelope("Cancelled", canceled.Message);
        }

        using var running = _callers.Enter(caller);
        try { return await bound.InvokeAsync(neuron, call.Arguments, cancellationToken).ConfigureAwait(true); }
        catch (UnauthorizedAccessException denied)
        {
            return OutcomeEnvelope("AccessDenied", denied.Message);
        }
        catch (OperationCanceledException canceled)
        {
            return OutcomeEnvelope("Cancelled", canceled.Message);
        }
        catch (InconsistentStateException error)
        {
            LogStateConflict(ServiceProvider.GetRequiredService<ILogger<NeuronHostGrainBase>>(), _key,
                bound.Contract.FullName ?? bound.Contract.Name, bound.Method.Name, error.StackTrace ?? string.Empty);
            throw;
        }
        finally { await Drain().ConfigureAwait(true); }
    }

    internal static JsonElement OutcomeEnvelope(string kind, string message)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("_digitalBrainOutcome", kind);
            writer.WriteString("message", message);
            writer.WriteEndObject();
        }

        return JsonElement.Parse(buffer.WrittenSpan);
    }

    public Task<JsonElement?> InvokeInterleaved(RuntimeInvocation call, CancellationToken cancellationToken = default)
    {
        RequireInterleaving(call);
        return Invoke(call, cancellationToken);
    }

    /// <inheritdoc />
    public async Task Post(RuntimeInvocation call)
    {
        var (neuron, bound, caller) = await Admitted(call).ConfigureAwait(true);
        using var running = _callers.Enter(caller);
        try { _ = await bound.InvokeAsync(neuron, call.Arguments, CancellationToken.None).ConfigureAwait(true); }
        finally { await Drain().ConfigureAwait(true); }
    }

    public Task PostInterleaved(RuntimeInvocation call)
    {
        RequireInterleaving(call);
        return Post(call);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<JsonElement> Stream(RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Orleans enumerates streams through its extension outside ordinary request admission, as before.
        var (neuron, bound, caller) = await Admitted(call, cancellationToken).ConfigureAwait(true);
        using var running = _callers.Enter(caller);
        await foreach (var item in bound.StreamAsync(neuron, call.Arguments, cancellationToken).ConfigureAwait(true)) { yield return item; }
    }

    /// <inheritdoc />
    public Task<JsonElement?> InspectState(CancellationToken cancellationToken = default)
    {
        if (_neuron is IStateInspectable inspectable)
        {
            return inspectable.InspectState(cancellationToken);
        }
        return Task.FromResult<JsonElement?>(null);
    }

    private void RequireInterleaving(RuntimeInvocation call)
    {
        var (neuron, bound) = PrepareFor(call);
        if (!CallPolicy.MayInterleave(neuron.GetType(), bound, call))
        { throw new BindingException($"{bound.Contract.FullName}.{bound.Method.Name} does not permit interleaving."); }
    }

    /// <inheritdoc />
    public async Task Admit(NeuronId subscriber, string[] signalAliases)
    {
        ArgumentNullException.ThrowIfNull(signalAliases);
        if (_neuron is not { } neuron) { throw new InvalidOperationException($"The neuron {_key} is not active."); }
        // Admission is decided under the subscriber's identity: a caller may not ask on behalf of another neuron (T-04-36).
        var caller = (RequestContext.Get(HostNeuronContext.CallerKey) as string) ?? _callers.Current?.Via?.ToString() ?? string.Empty;
        if (!string.Equals(caller, subscriber.ToString(), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Admission of {subscriber} was asked by '{caller}', not by the subscriber.");
        }
        var map = ServiceProvider.GetRequiredService<JournalPayloads>().Types;
        IReadOnlyList<Type> signals = [.. signalAliases.Select(alias => map.TryResolve(alias, out var type) ? type : throw new ArgumentException($"'{alias}' is not a registered [Signal] alias.", nameof(signalAliases)))];
        // The caller stamp comes from the call's RequestContext (the trusted edge's Stamp), never from the arguments (04-19).
        await NeuronAttachment.Admit(neuron, new SynapseRequest(subscriber, signals)).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async Task Nudge(long upTo)
    {
        if (_delivery is { } delivery)
        {
            await delivery.Nudged(new Position(upTo)).ConfigureAwait(true);
        }
    }

    /// <inheritdoc />
    public async Task Offer(NeuronId publisher, JournaledSignalPayload payload, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (_neuron is IEphemeralSink sink)
        {
            var payloads = ServiceProvider.GetRequiredService<JournalPayloads>();
            await sink.Offer(new JournaledSignal(publisher, 0, payloads.DecodeSignal(payload), at, payload.TraceId, payload.CausationId)).ConfigureAwait(true);
        }
    }

    /// <inheritdoc />
    public Task EnsureBrainWide(string[] signalAliases)
    {
        EnsureInstallsCaller();
        return _delivery?.EnsureBrainWide(signalAliases, (ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow(), false) ?? Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveBrainWide()
    {
        EnsureInstallsCaller();
        return _delivery?.RemoveBrainWide() ?? Task.CompletedTask;
    }

    // Reaction edges are wired at install time: only the installs neuron of this brain asks (OrleansInstallHooks).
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

    /// <inheritdoc />
    public Task CatchUp() => _delivery?.CatchUp() ?? Task.CompletedTask;

    /// <inheritdoc />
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

    // A timer or reminder tick: a turn on this grain that reaches Neuron.OnReminder as the scheduler of its brain, then runs
    // deferred work.
    private async Task Tick(string name, CancellationToken cancellationToken)
    {
        if (_neuron is not { } neuron) { return; }
        using var running = _callers.Enter(Caller.OfScheduler(_id.Brain));
        try { await NeuronAttachment.Remind(neuron, name, cancellationToken).ConfigureAwait(true); }
        finally { await Drain().ConfigureAwait(true); }
    }

    /// <summary>The contract <paramref name="contract"/> names on <paramref name="neuronClass"/>, or null when the class does not implement it.</summary>
    internal static Type? ContractOf(Type neuronClass, string contract)
        => CallPolicy.FindContract((neuronClass, contract));

    /// <summary>Binds <paramref name="call"/> against the contract it names on <paramref name="neuronClass"/>.</summary>
    /// <exception cref="BindingException">The class does not implement the contract, or the call does not bind.</exception>
    internal static CallDescriptor Bind(Type neuronClass, RuntimeInvocation call)
        => CallPolicy.Bind(Binder, neuronClass, call);

    private (Neuron Neuron, CallDescriptor Call) Prepare(RuntimeInvocation call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (_neuron is not { } neuron || _class is null) { throw new InvalidOperationException($"The neuron {_key} is not active."); }
        // The grain key decides brain, type and key; an invocation naming any other neuron is refused before neuron code runs.
        if (!string.Equals(call.Key, _key, StringComparison.Ordinal)) { throw new BindingException($"The call names {call.Key}, but this host runs {_key}."); }
        return (neuron, Bind(_class, call));
    }

    // Deferred work runs as the caller that deferred it: work an activation defers (a resumed restore) runs as the scheduler.
    private void Defer(Func<Task> work)
    {
        var caller = _callers.Current;
        _deferred.Enqueue(async () =>
        {
            using (_callers.Enter(caller))
            {
                await work().ConfigureAwait(true);
            }
        });
    }

    private async Task Drain()
    {
        while (_deferred.TryDequeue(out var work)) { await work().ConfigureAwait(true); }
        if (_unit is { } unit && !ServiceProvider.GetRequiredService<LiveBindings>().IsCurrent(unit.Brain, unit.Handle.Build))
        {
            this.DeactivateOnIdle();
        }
    }

    [LoggerMessage(EventId = 4130, Level = LogLevel.Error,
        Message = "State conflict in {Neuron} invoking {Contract}.{Method}. Stack: {Stack}")]
    private static partial void LogStateConflict(ILogger logger, string neuron, string contract, string method, string stack);
}
