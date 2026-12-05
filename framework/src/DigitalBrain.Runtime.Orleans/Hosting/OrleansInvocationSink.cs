using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Modules;
using DigitalBrain.Runtime.Orleans.Access;
using DigitalBrain.Runtime.Orleans.Synapses;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Hosting;

/// <summary>
/// The in-silo <see cref="IInvocationSink"/> behind <c>Get&lt;T&gt;(NeuronId)</c>: picks the host grain by the class's policy,
/// keys it <c>brain/type/key</c> and stamps the caller into RequestContext, where the host grain reads provenance.
/// </summary>
internal sealed class OrleansInvocationSink(
    IGrainFactory grains,
    NeuronTypeRegistry? types,
    NeuronId? caller,
    ICallerCarrier? callers = null,
    bool asKernel = false,
    Func<NeuronId, RuntimeInvocation, Task>? beforeStream = null,
    Type? callerClass = null,
    IBrainTransport? transport = null,
    IBrainActivityTap? activityTap = null,
    TimeProvider? time = null) : IInvocationSink
{
    private static readonly AsyncLocal<bool> ObservingHop = new();

    private readonly ICallerCarrier _callers = callers ?? OrleansCallerAmbient.Instance;
    private readonly OrleansNeuronDispatcher _dispatcher = new(grains, types);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    internal static bool IsObservingHop => ObservingHop.Value;

    // Async methods: the RequestContext change stays inside the call and never leaks back into the caller's flow.
    public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        using var _ = InProcessCallerScope.Enter();
        if (activityTap is not { IsEnabled: true } tap)
        {
            if (transport is not null && transport.IsRemote(target.Brain))
            {
                Hop(target);
                return await transport.InvokeRemoteAsync(target, Stamped(call), cancellationToken).ConfigureAwait(false);
            }

            var resolved = await ResolveHostAsync(target, call, cancellationToken).ConfigureAwait(false);
            Hop(target);
            return await OrleansNeuronDispatcher.InvokeAsync(resolved, Stamped(call), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var sourceNeuron = caller ?? _callers.Current?.Via;
        var traceId = CurrentCause.Stamp().TraceId ?? Activity.Current?.TraceId.ToString();
        var start = Stopwatch.GetTimestamp();
        var previousObserving = ObservingHop.Value;
        ObservingHop.Value = true;
        try
        {
            JsonElement? result;
            if (transport is not null && transport.IsRemote(target.Brain))
            {
                Hop(target);
                result = await transport.InvokeRemoteAsync(target, Stamped(call), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var resolved = await ResolveHostAsync(target, call, cancellationToken).ConfigureAwait(false);
                Hop(target);
                result = await OrleansNeuronDispatcher.InvokeAsync(resolved, Stamped(call), cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            tap.Record(new BrainActivityEvent(
                BrainActivityKind.NeuronInvoke,
                target.Brain,
                sourceNeuron,
                target,
                call.Contract,
                call.Method,
                traceId,
                (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                IsError: false,
                _time.GetUtcNow()));
            return result;
        }
        catch
        {
            tap.Record(new BrainActivityEvent(
                BrainActivityKind.NeuronInvoke,
                target.Brain,
                sourceNeuron,
                target,
                call.Contract,
                call.Method,
                traceId,
                (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                IsError: true,
                _time.GetUtcNow()));
            throw;
        }
        finally
        {
            ObservingHop.Value = previousObserving;
        }
    }

    public async Task Post(NeuronId target, RuntimeInvocation call)
    {
        using var _ = InProcessCallerScope.Enter();
        if (activityTap is not { IsEnabled: true } tap)
        {
            if (transport is not null && transport.IsRemote(target.Brain))
            {
                Hop(target);
                await transport.PostRemoteAsync(target, Stamped(call)).ConfigureAwait(false);
                return;
            }

            var resolved = await ResolveHostAsync(target, call, CancellationToken.None).ConfigureAwait(false);
            Hop(target);
            await OrleansNeuronDispatcher.PostAsync(resolved, Stamped(call)).ConfigureAwait(false);
            return;
        }

        var sourceNeuron = caller ?? _callers.Current?.Via;
        var traceId = CurrentCause.Stamp().TraceId ?? Activity.Current?.TraceId.ToString();
        var start = Stopwatch.GetTimestamp();
        var previousObserving = ObservingHop.Value;
        ObservingHop.Value = true;
        try
        {
            if (transport is not null && transport.IsRemote(target.Brain))
            {
                Hop(target);
                await transport.PostRemoteAsync(target, Stamped(call)).ConfigureAwait(false);
            }
            else
            {
                var resolved = await ResolveHostAsync(target, call, CancellationToken.None).ConfigureAwait(false);
                Hop(target);
                await OrleansNeuronDispatcher.PostAsync(resolved, Stamped(call)).ConfigureAwait(false);
            }

            tap.Record(new BrainActivityEvent(
                BrainActivityKind.NeuronInvoke,
                target.Brain,
                sourceNeuron,
                target,
                call.Contract,
                call.Method,
                traceId,
                (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                IsError: false,
                _time.GetUtcNow()));
        }
        catch
        {
            tap.Record(new BrainActivityEvent(
                BrainActivityKind.NeuronInvoke,
                target.Brain,
                sourceNeuron,
                target,
                call.Contract,
                call.Method,
                traceId,
                (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                IsError: true,
                _time.GetUtcNow()));
            throw;
        }
        finally
        {
            ObservingHop.Value = previousObserving;
        }
    }

    public async IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var _ = InProcessCallerScope.Enter();
        var resolved = await ResolveHostAsync(target, call, cancellationToken).ConfigureAwait(false);
        Hop(target);
        if (beforeStream is not null) { await beforeStream(target, call).ConfigureAwait(false); }
        await foreach (var item in resolved.Host.Stream(Stamped(call), cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false)) { yield return item; }
    }

    /// <summary>The host grain for <paramref name="target"/>, and the neuron class when this process loaded it.</summary>
    /// <exception cref="BindingException">The type is not hosted, or the call names another neuron.</exception>
    internal async Task<(INeuronHost Host, Type? NeuronClass)> Host(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        var resolved = await ResolveHostAsync(target, call, cancellationToken).ConfigureAwait(false);
        return (resolved.Host, resolved.NeuronClass);
    }

    private ValueTask<ResolvedNeuronHost> ResolveHostAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var key = target.ToString();
        if (!string.Equals(call.Key, key, StringComparison.Ordinal)) { throw new BindingException($"The call names {call.Key}, not {key}."); }
        return _dispatcher.ResolveAsync(target, cancellationToken: cancellationToken);
    }

    private readonly string _behavior = caller?.ToString() ?? string.Empty;

    // The caller's invocation is reused when it already carries this sink's provenance: no copy on the common path.
    private RuntimeInvocation Stamped(RuntimeInvocation call)
        => string.Equals(call.Behavior, _behavior, StringComparison.Ordinal) ? call : call with { Behavior = _behavior };

    private void Hop(NeuronId target)
    {
        var current = asKernel ? Caller.OfKernel(target.Brain) : _callers.Current;
        var inside = caller is not null || (current?.Inside ?? false) || (current?.Actor is Actor.Kernel or Actor.Scheduler or Actor.Module);
        var resolvedClass = callerClass ?? (caller is { } id && types is not null && types.TryGet(id.Type, out var c) ? c : null);
        var component = resolvedClass is not null ? ComponentRegistry.Of(resolvedClass) : null;
        _ = _callers.Enter(current?.Hop(via: caller ?? current.Via, inside: inside, component: component, from: caller, fromClass: resolvedClass));
    }
}
