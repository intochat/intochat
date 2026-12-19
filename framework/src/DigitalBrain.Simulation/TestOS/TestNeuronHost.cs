using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

internal sealed partial class TestNeuronHost(TestOS os, NeuronId id, Type neuronClass, UnitHandle? handle = null) : IDisposable
{
    private static readonly AsyncLocal<List<Func<Task>>?> Deferred = new();

    private readonly TurnScheduler _turns = new();
    private readonly SemaphoreSlim _activating = new(1, 1);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ITimer> _timers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _keepAlive = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ITimer> _reminders = new(StringComparer.Ordinal);
    private Neuron? _neuron;

    public NeuronId Id => id;

    public Type Class => neuronClass;

    public DateTimeOffset Created { get; } = os.Clock.GetUtcNow();

    public bool IsActive => _neuron is not null;

    public bool Stateless => Class.IsDefined(typeof(StatelessNeuronAttribute), false);

    public TestOS OS => os;

    internal Neuron? CurrentNeuron => _neuron;

    public void Drop() => _ = os.Track(Deactivate(DeactivationCause.Failed));

    public Task<JsonElement?> Invoke(RuntimeInvocation call, CancellationToken cancellationToken)
    {
        var (bound, interleave, _) = Bind(call);
        var work = os.Track(Turn(interleave, async neuron =>
        {
            using var running = TestCallerAmbient.Instance.Enter(await os.Access.Admit(Id, bound, cancellationToken).ConfigureAwait(false));
            return await bound.InvokeAsync(neuron, call.Arguments, cancellationToken).ConfigureAwait(false);
        }));
        return work.WaitAsync(os.Options.CallTimeout, os.Clock, cancellationToken);
    }

    public Task Post(RuntimeInvocation call)
    {
        var (bound, interleave, _) = Bind(call);
        _ = os.Track(Observe(Turn(interleave, async neuron =>
        {
            using var running = TestCallerAmbient.Instance.Enter(await os.Access.Admit(Id, bound).ConfigureAwait(false));
            return await bound.InvokeAsync(neuron, call.Arguments, CancellationToken.None).ConfigureAwait(false);
        })));
        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<JsonElement> Stream(RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (bound, _, _) = Bind(call);
        using var running = TestCallerAmbient.Instance.Enter(await os.Access.Admit(Id, bound, cancellationToken).ConfigureAwait(false));
        var neuron = await Activated().ConfigureAwait(false);
        await foreach (var item in bound.StreamAsync(neuron, call.Arguments, cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    internal Task<JournalRecord?> ReadStoredAsync(NeuronId owner, string stateName, CancellationToken ct)
        => ((IBrainJournal)os.Journal(owner.Brain)).ReadRecord(owner, stateName, ct);

    public Task Activate() => Turn(interleave: false, _ => Task.FromResult(0));

    public Task Deactivate(DeactivationCause cause) => _turns.Run(interleave: false, async () =>
    {
        await DeactivateNow(cause).ConfigureAwait(false);
        return 0;
    });

    public async Task<T> Turn<T>(bool interleave, Func<Neuron, Task<T>> body)
    {
        var deferred = new List<Func<Task>>();
        try
        {
            return await _turns.Run(interleave, async () =>
            {
                Deferred.Value = deferred;
                var neuron = await Activated().ConfigureAwait(false);
                return await body(neuron).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        finally
        {
            if (deferred.Count > 0) { _ = os.Track(Observe(RunDeferred(deferred))); }
        }
    }

    public void Defer(Func<Task> work)
    {
        var caller = TestCallerAmbient.Instance.Current;
        var deferring = work;
        work = async () =>
        {
            using (TestCallerAmbient.Instance.Enter(caller))
            {
                await deferring().ConfigureAwait(false);
            }
        };
        if (Deferred.Value is { } turn) { turn.Add(work); }
        else { _ = os.Track(Observe(RunDeferred([work]))); }
    }

    private (CallDescriptor Bound, bool Interleave, bool OneWay) Bind(RuntimeInvocation call)
    {
        var caller = TestCallerAmbient.Instance.Current;
        var foreign = caller is not null && caller.Actor is not Actor.Kernel && caller.Brain != Id.Brain && !Id.Brain.IsSystem;
        CallDescriptor bound;
        try { bound = CallPolicy.Bind(os.Binder, Class, call); }
        catch (BindingException) when (foreign) { throw AccessGate.CrossBrainViolation(caller!.Brain, Id.Brain); }
        os.Access.EnsureCrossBrainWall(Id, bound);
        return (bound, CallPolicy.MayInterleave(Class, bound, call), bound.Method.IsDefined(typeof(OneWayCallAttribute), false));
    }

    private async Task<Neuron> Activated()
    {
        if (_neuron is { } active) { return active; }
        await _activating.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_neuron is { } raced) { return raced; }
            if (handle is null && Class.Assembly.IsCollectible)
            {
                handle = await os.Resolver.Resolve(Id.Brain, Id.Type, UnitView.Live, CancellationToken.None).ConfigureAwait(false);
                if (handle is not null) { os.RecordLiveCatalog(Id.Brain, handle); }
            }
            var context = new TestNeuronContext(this);
            var neuron = Construct(context.Services);
            NeuronAttachment.Attach(neuron, context);
            using (TestCallerAmbient.Instance.Enter(Caller.OfScheduler(Id.Brain)))
            {
                await NeuronAttachment.Activate(neuron, CancellationToken.None).ConfigureAwait(false);
            }
            _neuron = neuron;
            os.Delivery.Activated(this);
            return neuron;
        }
        finally { _activating.Release(); }
    }

    private async Task DeactivateNow(DeactivationCause cause)
    {
        if (_neuron is not { } neuron) { return; }
        _neuron = null;
        lock (_gate)
        {
            foreach (var timer in _timers.Values) { timer.Dispose(); }
            _timers.Clear();
        }
        await NeuronAttachment.Deactivate(neuron, cause, CancellationToken.None).ConfigureAwait(false);
        handle?.Dispose();
        handle = null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "TestOS neuron classes and their public constructors are preserved by AotPreservationGenerator.")]
    private Neuron Construct(IServiceProvider services)
    {
        var constructor = Class.GetConstructors().OrderByDescending(candidate => candidate.GetParameters().Length).FirstOrDefault()
            ?? throw new InvalidOperationException($"{Class.FullName} has no public constructor.");
        var arguments = constructor.GetParameters().Select(parameter => (parameter.ParameterType == typeof(SynapseCatalog) ? os.Catalog : services.GetService(parameter.ParameterType))
            ?? (parameter.HasDefaultValue ? parameter.DefaultValue
                : throw new InvalidOperationException($"{Class.FullName} needs a {parameter.ParameterType.Name} that TestOSOptions.Services does not provide."))).ToArray();
        try { return (Neuron)constructor.Invoke(arguments); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static async Task RunDeferred(List<Func<Task>> work)
    {
        await Task.Yield();
        foreach (var item in work) { await item().ConfigureAwait(false); }
    }

    private async Task Observe(Task work)
    {
        try { await work.ConfigureAwait(false); }
        catch (Exception error) when (error is not OutOfMemoryException) { os.Fail(error); }
    }
}
