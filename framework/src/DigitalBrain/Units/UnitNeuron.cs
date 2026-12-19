using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Units;

internal sealed partial class UnitNeuron<TState> : Neuron<StoredUnit<TState>>, ISynapseReceiver, IViewReader, IScreen, IUnit, IStateReader, IStateInspectable
    where TState : class, new()
{
    private readonly ISynapseCatalogSource _catalog;
    private readonly ILogger _logger;
    private readonly string _stateAlias;
    private UnitMachine<TState>? _machine;
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private SynapseCatalog? _boundTo;
    private UnitFunctions<TState>? _functions;

    public UnitNeuron(ISynapseCatalogSource catalog, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _catalog = catalog;
        _logger = loggerFactory.CreateLogger("DigitalBrain.Synapses");
        _stateAlias = catalog.Of(typeof(TState)).States.FirstOrDefault(s => s.Value == typeof(TState)).Key
            ?? throw new ArgumentException($"{typeof(TState).FullName} is not a [State] partial record of the catalog.", nameof(catalog));
    }

    private UnitMachine<TState> Machine => _machine ??= new UnitMachine<TState>(_stateAlias, Id.ToString());

    private UnitFunctions<TState> Functions
    {
        get
        {
            var current = _catalog.Of(typeof(TState));
            if (ReferenceEquals(current, _boundTo) && _functions is not null) { return _functions; }
            _boundTo = current;
            return _functions = UnitFunctions<TState>.Bind(current) ?? _functions
                ?? throw new InvalidOperationException($"No unit functions bound for {typeof(TState).Name}");
        }
    }

    Task<JsonElement?> IStateInspectable.InspectState(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<JsonElement?>(State.State is { } state ? PooledJson.Encode(state, typeof(TState)) : null);
    }

    internal override async Task<StoredUnit<TState>?> LoadState()
    {
        var stored = await base.LoadState().ConfigureAwait(true);
        return stored?.View is { } view ? stored with { View = view with { View = UI.LegacyViewJson.Normalize(view.View) } } : stored;
    }

    protected override Task OnActivate(CancellationToken cancellationToken) => OnActivateAsync(cancellationToken);

    private async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        if (!_catalog.Static.States.ContainsKey(_stateAlias) && State.View is null) { await RenderView().ConfigureAwait(true); }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Initial view failure must not prevent activation.")]
    private async Task RenderView()
    {
        var step = Machine.Start(State);
        foreach (var view in Functions.Views)
        {
            try { step = await RunViewSynapseAsync(view, step).ConfigureAwait(true); }
            catch (Exception error) when (error is not OutOfMemoryException) { UnitLog.InitialViewFailed(_logger, error); }
        }
        if (step.View is null)
        {
            using var doc = JsonDocument.Parse("{}");
            step = step with { View = new PublishedView(_stateAlias, 1, doc.RootElement.Clone()), Signals = [.. step.Signals, new ViewChanged(_stateAlias, 1)] };
        }
        if (step.Signals.Count > 0) { await Save(new StoredUnit<TState>(State.State, step.View), step.Signals).ConfigureAwait(true); }
    }

    private async Task<UnitStep<TState>> RunViewSynapseAsync(BoundFunction view, UnitStep<TState> step)
    {
        await Run(view, UnitCall.None, step.State, null, result =>
        {
            (step, var outcome) = Machine.Viewed(step, result);
            if (outcome == ViewOutcome.DeclaresBy) { UnitLog.ViewDeclaresBy(_logger, view.Name); }
            else if (outcome == ViewOutcome.NotAView && _warned.Add(view.Name)) { UnitLog.ViewNotStored(_logger, view.Name, result?.GetType().FullName ?? "null"); }
            return Task.FromResult(outcome == ViewOutcome.DeclaresBy ? "refused" : "viewed");
        }, CancellationToken.None).ConfigureAwait(true);
        return step;
    }

    public Task<PublishedView?> Open() => Read(_stateAlias);
    public Task<PublishedView?> Read(string? alias = null)
        => Task.FromResult(State.View is { } view && (alias is null || string.Equals(view.Alias, alias, StringComparison.Ordinal)) ? view : null);
    Task<PublishedView?> IViewReader.Read(string alias) => Read(alias);

    Task<JsonElement> IStateReader.Read(string alias) =>
        Task.FromResult(State.State is not null && string.Equals(Functions.Alias, alias, StringComparison.Ordinal)
            ? PooledJson.Encode(State.State, typeof(TState)) : UnitLimits.NoResult);

    public Task Receive(Signal signal, CancellationToken ct) { ArgumentNullException.ThrowIfNull(signal); return Turn(signal, null, null, null, null, ct); }

    public Task Receive(JournaledSignal journaled, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(journaled);
        return Turn(journaled.Signal, journaled.TraceId, journaled.CausationId, null, Causation.Address(journaled.Publisher, journaled.Sequence), ct);
    }

    public Task Dispatch(UI.Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Target != ".") { return Task.FromException(new ActivationRefusedException(ActivationRefusedException.UnknownChild)); }
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Signal);
        var emitted = new EmittedSignal(command.Signal, ViewNodes.Payload(command.Args, fieldValue: null, by: Context.Caller?.For?.Principal));
        return Turn(emitted, Context.TraceId, null, said: emitted, null, CancellationToken.None);
    }

    public Task<PublishedView?> ReadChild(string path)
        => Task.FromException<PublishedView?>(new ActivationRefusedException(ActivationRefusedException.UnknownChild));

    public Task Request(string signal, JsonElement? args = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        var emitted = new EmittedSignal(signal, ViewNodes.Payload(args, fieldValue: null, by: null));
        return Turn(emitted, Context.TraceId, null, said: emitted, null, CancellationToken.None);
    }

    public async Task<Answer> Handle(Ask ask, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ct.ThrowIfCancellationRequested();
        try { return await HandleCoreAsync(ask, ct).ConfigureAwait(true); }
        catch (OperationCanceledException) { return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Cancelled, default, "Cancelled", 0, "Operation cancelled or timed out."); }
        catch (Exception ex) { return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Failed, default, ex.Message, 0, ex.GetType().Name); }
    }

    private async Task<Answer> HandleCoreAsync(Ask ask, CancellationToken ct)
    {
        if (string.Equals(ask.Operation, "state", StringComparison.OrdinalIgnoreCase) || string.Equals(ask.Operation, "readState", StringComparison.OrdinalIgnoreCase))
        {
            return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Ok, State.State is not null ? PooledJson.Encode(State.State, typeof(TState)) : UnitLimits.NoResult, null, 0);
        }
        if (string.Equals(ask.Operation, "view", StringComparison.OrdinalIgnoreCase) || string.Equals(ask.Operation, "readView", StringComparison.OrdinalIgnoreCase))
        {
            return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Ok, State.View is not null ? PooledJson.Encode(State.View, typeof(PublishedView)) : UnitLimits.NoResult, null, 0);
        }
        var payload = ask.Arguments.ValueKind is JsonValueKind.Undefined ? UnitLimits.NoResult : ask.Arguments;
        var signal = new EmittedSignal(ask.Operation, payload);
        await Turn(signal, Context.TraceId, null, said: signal, null, ct).ConfigureAwait(true);
        return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Ok, State.State is not null ? PooledJson.Encode(State.State, typeof(TState)) : UnitLimits.NoResult, null, 0);
    }

    private async Task Turn(Signal signal, string? traceId, string? causationId, Signal? said, string? causeAddress, CancellationToken ct)
    {
        if (string.Equals(SignalAliases.Of(signal), "unit.answered", StringComparison.Ordinal)) { return; }
        var step = await ExecuteReactionsAsync(signal, traceId, causationId, said, causeAddress, ct).ConfigureAwait(true);
        ExceptionDispatchInfo? viewFailed = null;
        if (step.Changed) { (step, viewFailed) = await RenderChangedViewsAsync(step).ConfigureAwait(true); }
        if (step.Changed) { await Save(step.Stored, said is null ? step.Signals : [said, .. step.Signals]).ConfigureAwait(true); }
        else if (said is not null) { await Publish(said).ConfigureAwait(true); }
        viewFailed?.Throw();
    }

    private async Task<UnitStep<TState>> ExecuteReactionsAsync(
        Signal signal, string? traceId, string? causationId, Signal? said, string? causeAddress, CancellationToken ct)
    {
        var call = new UnitCall(signal, traceId, causationId);
        var step = Machine.Start(State);
        try
        {
            foreach (var reaction in Functions.ReactionsTo(signal))
            {
                await Run(reaction, call, step.State, causeAddress, result => { step = ApplyReaction(step, signal, result, out var outcome); return Task.FromResult(outcome); }, ct).ConfigureAwait(true);
            }
            if (step.Changed) { UnitLimits.RequireFits(step.State, Id); }
            return step;
        }
        catch when (said is not null) { await Publish(said).ConfigureAwait(true); throw; }
    }

    private UnitStep<TState> ApplyReaction(UnitStep<TState> step, Signal signal, object? result, out string outcome)
    {
        var next = Machine.Reacted(step, signal, result);
        if (result is Reaction<TState> { Asks.Count: > 0 } withAsks)
        {
            next = next with { Signals = [.. next.Signals, new Asked(Id.Type, Guid.NewGuid().ToString("N"), withAsks.Asks)] };
        }
        outcome = ReferenceEquals(next, step) ? "unchanged" : "saved";
        return next;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "View failure is rethrown after state persistence.")]
    private async Task<(UnitStep<TState> Step, ExceptionDispatchInfo? Failure)> RenderChangedViewsAsync(UnitStep<TState> step)
    {
        ExceptionDispatchInfo? viewFailed = null;
        foreach (var view in Functions.Views)
        {
            try { step = await RunViewSynapseAsync(view, step).ConfigureAwait(true); }
            catch (Exception error) { viewFailed ??= ExceptionDispatchInfo.Capture(error); }
        }
        return (step, viewFailed);
    }

    private async Task Run(BoundFunction function, UnitCall call, TState state, string? causeAddress, Func<object?, Task<string>> settle, CancellationToken ct)
    {
        var neuron = Id.ToString();
        var arriving = call.Signal is null ? Functions.Alias : SignalAliases.Of(call.Signal);
        await PublishEphemeral(new SynapseStarted(neuron, function.Name, arriving)).ConfigureAwait(true);
        var clock = Stopwatch.StartNew();
        try
        {
            var outcome = await settle(await function.Invoke(call, state, ct).ConfigureAwait(true)).ConfigureAwait(true);
            await PublishEphemeral(new SynapseFinished(neuron, function.Name, outcome, clock.Elapsed.TotalMilliseconds)).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            await PublishEphemeral(new SynapseFinished(neuron, function.Name, "failed", clock.Elapsed.TotalMilliseconds)).ConfigureAwait(true);
            await TryPublishSynapseFailedAsync(function.Name, arriving, causeAddress, error).ConfigureAwait(true);
            throw;
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Signal publication failure must not mask the original error.")]
    private async Task TryPublishSynapseFailedAsync(string functionName, string arriving, string? causeAddress, Exception error)
    {
        if (string.Equals(arriving, "synapse.failed", StringComparison.Ordinal)) { return; }
        var message = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try { await Publish(new SynapseFailed(Functions.Alias, functionName, arriving, causeAddress, error.GetType().Name, message)).ConfigureAwait(true); }
        catch (Exception publishError) when (publishError is not OutOfMemoryException) { UnitLog.PublishSynapseFailed(_logger, publishError); }
    }
}
