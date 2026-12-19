using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal abstract partial class NeuronHostGrainBase
{
    private Caller? ForeignCaller()
        => _callers.Current is { } caller
            && !string.Equals(caller.Brain.Value, _id.Brain.Value, StringComparison.Ordinal)
            && !_id.Brain.IsSystem
            && caller.Actor is not Actor.Kernel
                ? caller
                : null;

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

    public async Task<JsonElement?> Invoke(RuntimeInvocation call, CancellationToken cancellationToken = default)
    {
        Neuron neuron;
        CallDescriptor bound;
        Caller caller;
        try
        {
            (neuron, bound, caller) = await Admitted(call, cancellationToken).ConfigureAwait(true);
        }
        catch (UnauthorizedAccessException denied) { return OutcomeEnvelope("AccessDenied", denied.Message); }
        catch (OperationCanceledException canceled) { return OutcomeEnvelope("Cancelled", canceled.Message); }

        return await InvokeAdmittedAsync(neuron, bound, caller, call, cancellationToken).ConfigureAwait(true);
    }

    private async Task<JsonElement?> InvokeAdmittedAsync(
        Neuron neuron, CallDescriptor bound, Caller caller, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        using var running = _callers.Enter(caller);
        try { return await bound.InvokeAsync(neuron, call.Arguments, cancellationToken).ConfigureAwait(true); }
        catch (UnauthorizedAccessException denied) { return OutcomeEnvelope("AccessDenied", denied.Message); }
        catch (OperationCanceledException canceled) { return OutcomeEnvelope("Cancelled", canceled.Message); }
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

    public async IAsyncEnumerable<JsonElement> Stream(RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (neuron, bound, caller) = await Admitted(call, cancellationToken).ConfigureAwait(true);
        using var running = _callers.Enter(caller);
        await foreach (var item in bound.StreamAsync(neuron, call.Arguments, cancellationToken).ConfigureAwait(true)) { yield return item; }
    }

    public Task<JsonElement?> InspectState(CancellationToken cancellationToken = default)
        => _neuron is IStateInspectable inspectable ? inspectable.InspectState(cancellationToken) : Task.FromResult<JsonElement?>(null);

    private void RequireInterleaving(RuntimeInvocation call)
    {
        var (neuron, bound) = PrepareFor(call);
        if (!CallPolicy.MayInterleave(neuron.GetType(), bound, call))
        { throw new BindingException($"{bound.Contract.FullName}.{bound.Method.Name} does not permit interleaving."); }
    }

    private (Neuron Neuron, CallDescriptor Call) Prepare(RuntimeInvocation call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (_neuron is not { } neuron || _class is null) { throw new InvalidOperationException($"The neuron {_key} is not active."); }
        if (!string.Equals(call.Key, _key, StringComparison.Ordinal)) { throw new BindingException($"The call names {call.Key}, but this host runs {_key}."); }
        return (neuron, Bind(_class, call));
    }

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
}
