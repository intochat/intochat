using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Units;

internal static partial class UnitLimits
{
    public static readonly TimeSpan ReactionTimeout = TimeSpan.FromSeconds(5);
    public const int MaxStateBytes = 2 * 1024 * 1024;
    internal static readonly JsonElement NoResult = ParseNullElement();

    private static JsonElement ParseNullElement()
    {
        using var doc = JsonDocument.Parse("null");
        return doc.RootElement.Clone();
    }

    public static void RequireFits<TState>(TState state, NeuronId id)
    {
        var bytes = RuntimeProtocol.SerializeToUtf8Bytes(state, typeof(TState));
        if (bytes.Length > MaxStateBytes)
        {
            throw new InvalidOperationException(
                $"State '{typeof(TState).Name}' of neuron '{id}' serialized to {bytes.Length} bytes, exceeding the {MaxStateBytes}-byte cap.");
        }
    }
}

internal static partial class UnitLog
{
    [Microsoft.Extensions.Logging.LoggerMessage(EventId = 4140, EventName = "ViewNotStored", Level = Microsoft.Extensions.Logging.LogLevel.Warning,
        Message = "View synapse {Synapse} returned {Type}, not a DigitalBrain.UI.View; its result is not stored or announced.")]
    public static partial void ViewNotStored(Microsoft.Extensions.Logging.ILogger logger, string synapse, string type);

    [Microsoft.Extensions.Logging.LoggerMessage(EventId = 4141, EventName = "ViewDeclaresBy", Level = Microsoft.Extensions.Logging.LogLevel.Warning,
        Message = "View synapse {Synapse} declares the host-reserved \"by\" in a command's args; the view is refused and not published.")]
    public static partial void ViewDeclaresBy(Microsoft.Extensions.Logging.ILogger logger, string synapse);
}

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
        var current = catalog.Of(typeof(TState));
        _stateAlias = current.States.FirstOrDefault(s => s.Value == typeof(TState)).Key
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
        var state = State.State;
        if (state is null) { return Task.FromResult<JsonElement?>(null); }
        var type = typeof(TState);
        return Task.FromResult<JsonElement?>(PooledJson.Encode(state, type));
    }

    // A view stored before every action was a command: a legacy emit in it reads as the command it means until the next render.
    internal override async Task<StoredUnit<TState>?> LoadState()
    {
        var stored = await base.LoadState().ConfigureAwait(true);
        return stored?.View is { } view ? stored with { View = view with { View = DigitalBrain.UI.LegacyViewJson.Normalize(view.View) } } : stored;
    }

    protected override Task OnActivate(CancellationToken cancellationToken) => OnActivateAsync(cancellationToken);

    private async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        var isRuntimeUnit = !_catalog.Static.States.ContainsKey(_stateAlias);
        if (isRuntimeUnit && State.View is null)
        {
            await RenderView().ConfigureAwait(true);
        }
    }

    private async Task RenderView()
    {
        var functions = Functions;
        var step = Machine.Start(State);
        foreach (var view in functions.Views)
        {
#pragma warning disable CA1031
            try
            {
                await Run(view, UnitCall.None, step.State, null, result =>
                {
                    (step, var outcome) = Machine.Viewed(step, result);
                    if (outcome == ViewOutcome.DeclaresBy) { UnitLog.ViewDeclaresBy(_logger, view.Name); }
                    else if (outcome == ViewOutcome.NotAView && _warned.Add(view.Name)) { UnitLog.ViewNotStored(_logger, view.Name, result?.GetType().FullName ?? "null"); }
                    return Task.FromResult(outcome == ViewOutcome.DeclaresBy ? "refused" : "viewed");
                }, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Warn_Rendering_initial_synapse_view_faile(_logger, error);
            }
#pragma warning restore CA1031
        }

        if (step.View is null)
        {
            using var doc = JsonDocument.Parse("{}");
            var empty = doc.RootElement.Clone();
            var view = new PublishedView(_stateAlias, 1, empty);
            step = step with { View = view, Signals = [.. step.Signals, new ViewChanged(_stateAlias, 1)] };
        }

        if (step.Signals.Count > 0)
        {
            var stored = new StoredUnit<TState>(State.State, step.View);
            await Save(stored, step.Signals).ConfigureAwait(true);
        }
    }

    public Task<PublishedView?> Open() => Read(_stateAlias);

    public Task<PublishedView?> Read(string? alias = null) =>
        Task.FromResult(State.View is { } view && (alias is null || string.Equals(view.Alias, alias, StringComparison.Ordinal)) ? view : null);

    Task<PublishedView?> IViewReader.Read(string alias) => Read(alias);

    Task<JsonElement> IStateReader.Read(string alias) =>
        Task.FromResult(State.State is not null && string.Equals(Functions.Alias, alias, StringComparison.Ordinal)
            ? PooledJson.Encode(State.State, typeof(TState))
            : UnitLimits.NoResult);

    public Task Receive(Signal signal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Turn(signal, null, null, null, ct);
    }

    public Task Receive(JournaledSignal journaled, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(journaled);
        return Turn(journaled.Signal, journaled.TraceId, journaled.CausationId, null, ct,
            causeAddress: Causation.Address(journaled.Publisher, journaled.Sequence));
    }

    // A unit has no UI children: only "." reaches it. The reaction hears who acted from the kernel-stamped caller, never from the
    // args, as a screen's does (Screen.Send): a declared "by" is replaced or dropped.
    public Task Dispatch(DigitalBrain.UI.Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Target != ".") { return Task.FromException(new ActivationRefusedException(ActivationRefusedException.UnknownChild)); }
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Signal);
        var emitted = new EmittedSignal(command.Signal, ViewNodes.Payload(command.Args, fieldValue: null, by: Context.Caller?.For?.Principal));
        return Turn(emitted, Context.TraceId, null, said: emitted, CancellationToken.None);
    }

    // A unit has no UI children: no key path reaches a child.
    public Task<PublishedView?> ReadChild(string path)
        => Task.FromException<PublishedView?>(new ActivationRefusedException(ActivationRefusedException.UnknownChild));

    public Task Request(string signal, JsonElement? args = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        var emitted = new EmittedSignal(signal, ViewNodes.Payload(args, fieldValue: null, by: null));
        return Turn(emitted, Context.TraceId, null, said: emitted, CancellationToken.None);
    }

    public async Task<Answer> Handle(Ask ask, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ct.ThrowIfCancellationRequested();
        try
        {
            if (string.Equals(ask.Operation, "state", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ask.Operation, "readState", StringComparison.OrdinalIgnoreCase))
            {
                var val = State.State is not null
                    ? PooledJson.Encode(State.State, typeof(TState))
                    : UnitLimits.NoResult;
                return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Ok, val, null, 0);
            }
            if (string.Equals(ask.Operation, "view", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ask.Operation, "readView", StringComparison.OrdinalIgnoreCase))
            {
                var val = State.View is not null
                    ? PooledJson.Encode(State.View, typeof(PublishedView))
                    : UnitLimits.NoResult;
                return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Ok, val, null, 0);
            }

            var payload = ask.Arguments.ValueKind is JsonValueKind.Undefined
                ? UnitLimits.NoResult
                : ask.Arguments;
            var signal = new EmittedSignal(ask.Operation, payload);
            await Turn(signal, Context.TraceId, null, said: signal, ct).ConfigureAwait(true);
            var resultState = State.State is not null
                ? PooledJson.Encode(State.State, typeof(TState))
                : UnitLimits.NoResult;
            return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Ok, resultState, null, 0);
        }
        catch (OperationCanceledException)
        {
            return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Cancelled, default, "Cancelled", 0, "Operation cancelled or timed out.");
        }
        catch (Exception ex)
        {
            return new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Failed, default, ex.Message, 0, ex.GetType().Name);
        }
    }

    private async Task Turn(Signal signal, string? traceId, string? causationId, Signal? said, CancellationToken ct, string? causeAddress = null)
    {
        if (string.Equals(SignalAliases.Of(signal), "unit.answered", StringComparison.Ordinal)) { return; }

        var functions = Functions;
        var call = new UnitCall(signal, traceId, causationId);
        var step = Machine.Start(State);

        try
        {
            foreach (var reaction in functions.ReactionsTo(signal))
            {
                await Run(reaction, call, step.State, causeAddress, result =>
                {
                    var next = Machine.Reacted(step, signal, result);
                    if (result is Reaction<TState> { Asks.Count: > 0 } withAsks)
                    {
                        var asked = new Asked(Id.Type, Guid.NewGuid().ToString("N"), withAsks.Asks);
                        next = next with { Signals = [.. next.Signals, asked] };
                    }
                    var outcome = ReferenceEquals(next, step) ? "unchanged" : "saved";
                    step = next;
                    return Task.FromResult(outcome);
                }, ct).ConfigureAwait(true);
            }

            if (step.Changed) { UnitLimits.RequireFits(step.State, Id); }
        }
        catch when (said is not null)
        {
            await Publish(said).ConfigureAwait(true);
            throw;
        }

        ExceptionDispatchInfo? viewFailed = null;
        if (step.Changed)
        {
            foreach (var view in functions.Views)
            {
#pragma warning disable CA1031
                try
                {
                    await Run(view, UnitCall.None, step.State, null, result =>
                    {
                        (step, var outcome) = Machine.Viewed(step, result);
                        if (outcome == ViewOutcome.DeclaresBy) { UnitLog.ViewDeclaresBy(_logger, view.Name); }
                        else if (outcome == ViewOutcome.NotAView && _warned.Add(view.Name)) { UnitLog.ViewNotStored(_logger, view.Name, result?.GetType().FullName ?? "null"); }
                        return Task.FromResult(outcome == ViewOutcome.DeclaresBy ? "refused" : "viewed");
                    }, CancellationToken.None).ConfigureAwait(true);
                }
                catch (Exception error) { viewFailed ??= ExceptionDispatchInfo.Capture(error); }
#pragma warning restore CA1031
            }
        }

        if (step.Changed)
        {
            await Save(step.Stored, said is null ? step.Signals : [said, .. step.Signals]).ConfigureAwait(true);
        }
        else if (said is not null)
        {
            await Publish(said).ConfigureAwait(true);
        }

        viewFailed?.Throw();
    }

    private async Task Run(BoundFunction function, UnitCall call, TState state, string? causeAddress, Func<object?, Task<string>> settle, CancellationToken ct)
    {
        var neuron = Id.ToString();
        var arriving = call.Signal is null ? Functions.Alias : SignalAliases.Of(call.Signal);
        await PublishEphemeral(new SynapseStarted(neuron, function.Name, arriving)).ConfigureAwait(true);
        var clock = Stopwatch.StartNew();
        string outcome;

        try
        {
            var result = await function.Invoke(call, state, ct).ConfigureAwait(true);
            outcome = await settle(result).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            await PublishEphemeral(new SynapseFinished(neuron, function.Name, "failed", clock.Elapsed.TotalMilliseconds)).ConfigureAwait(true);
            if (!string.Equals(arriving, "synapse.failed", StringComparison.Ordinal))
            {
                var message = error.Message.Length > 500 ? error.Message[..500] : error.Message;
#pragma warning disable CA1031
                try { await Publish(new SynapseFailed(Functions.Alias, function.Name, arriving, causeAddress, error.GetType().Name, message)).ConfigureAwait(true); }
                catch (Exception publishError) when (publishError is not OutOfMemoryException)
                {
                    Warn_Publishing_SynapseFailed_signal_fail(_logger, publishError);
                }
#pragma warning restore CA1031
            }
            throw;
        }

        await PublishEphemeral(new SynapseFinished(neuron, function.Name, outcome, clock.Elapsed.TotalMilliseconds)).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rendering initial synapse view failed.")]
    private static partial void Warn_Rendering_initial_synapse_view_faile(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing SynapseFailed signal failed.")]
    private static partial void Warn_Publishing_SynapseFailed_signal_fail(ILogger logger, Exception exception);
}
