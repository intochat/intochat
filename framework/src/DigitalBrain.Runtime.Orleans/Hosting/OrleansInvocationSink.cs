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
    TimeProvider? time = null,
    Caller? explicitCaller = null) : IInvocationSink
{
    private static readonly AsyncLocal<bool> ObservingHop = new();

    private readonly ICallerCarrier _callers = callers ?? OrleansCallerAmbient.Instance;
    private readonly OrleansNeuronDispatcher _dispatcher = new(grains, types);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly string _behavior = caller?.ToString() ?? string.Empty;
    private readonly Caller? _explicitCaller = explicitCaller;

    internal static bool IsObservingHop => ObservingHop.Value;

    public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken) =>
        Invoke(target, call, null, cancellationToken);

    public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, TimeSpan? timeout, CancellationToken cancellationToken) =>
        DispatchObservedAsync(
            target,
            call,
            static (tr, id, stamped, ct) => tr.InvokeRemoteAsync(id, stamped, ct),
            (resolved, stamped, ct) => OrleansNeuronDispatcher.InvokeAsync(resolved, stamped, cancellationToken: ct, timeout: timeout),
            cancellationToken);

    public Task Post(NeuronId target, RuntimeInvocation call) =>
        DispatchObservedAsync<JsonElement?>(
            target,
            call,
            static async (tr, id, stamped, ct) => { await tr.PostRemoteAsync(id, stamped, ct).ConfigureAwait(false); return null; },
            static async (resolved, stamped, _) => { await OrleansNeuronDispatcher.PostAsync(resolved, stamped).ConfigureAwait(false); return null; },
            CancellationToken.None);

    private async Task<T> DispatchObservedAsync<T>(
        NeuronId target,
        RuntimeInvocation call,
        Func<IBrainTransport, NeuronId, RuntimeInvocation, CancellationToken, Task<T>> remoteCall,
        Func<ResolvedNeuronHost, RuntimeInvocation, CancellationToken, Task<T>> localCall,
        CancellationToken cancellationToken)
    {
        using var _ = InProcessCallerScope.Enter();
        if (activityTap is not { IsEnabled: true } tap)
        {
            return await ExecuteCoreAsync(target, call, remoteCall, localCall, cancellationToken).ConfigureAwait(false);
        }

        return await DispatchTappedAsync(tap, target, call, remoteCall, localCall, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> DispatchTappedAsync<T>(
        IBrainActivityTap tap,
        NeuronId target,
        RuntimeInvocation call,
        Func<IBrainTransport, NeuronId, RuntimeInvocation, CancellationToken, Task<T>> remoteCall,
        Func<ResolvedNeuronHost, RuntimeInvocation, CancellationToken, Task<T>> localCall,
        CancellationToken cancellationToken)
    {
        var sourceNeuron = caller ?? _callers.Current?.Via;
        var traceId = CurrentCause.Stamp().TraceId ?? Activity.Current?.TraceId.ToString();
        var start = Stopwatch.GetTimestamp();
        var previousObserving = ObservingHop.Value;
        ObservingHop.Value = true;
        try
        {
            var result = await ExecuteCoreAsync(target, call, remoteCall, localCall, cancellationToken).ConfigureAwait(false);
            RecordActivity(tap, target, sourceNeuron, call, traceId, start, isError: false);
            return result;
        }
        catch
        {
            RecordActivity(tap, target, sourceNeuron, call, traceId, start, isError: true);
            throw;
        }
        finally
        {
            ObservingHop.Value = previousObserving;
        }
    }

    private async Task<T> ExecuteCoreAsync<T>(
        NeuronId target,
        RuntimeInvocation call,
        Func<IBrainTransport, NeuronId, RuntimeInvocation, CancellationToken, Task<T>> remoteCall,
        Func<ResolvedNeuronHost, RuntimeInvocation, CancellationToken, Task<T>> localCall,
        CancellationToken cancellationToken)
    {
        if (transport is not null && transport.IsRemote(target.Brain))
        {
            using var remoteHop = Hop(target);
            return await remoteCall(transport, target, Stamped(call), cancellationToken).ConfigureAwait(false);
        }

        var resolved = await ResolveHostAsync(target, call, cancellationToken).ConfigureAwait(false);
        using var localHop = Hop(target);
        return await localCall(resolved, Stamped(call), cancellationToken).ConfigureAwait(false);
    }

    private void RecordActivity(IBrainActivityTap tap, NeuronId target, NeuronId? sourceNeuron, RuntimeInvocation call, string? traceId, long start, bool isError) =>
        tap.Record(new BrainActivityEvent(
            BrainActivityKind.NeuronInvoke,
            target.Brain,
            sourceNeuron,
            target,
            call.Contract,
            call.Method,
            traceId,
            (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
            isError,
            _time.GetUtcNow()));

    public async IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var _ = InProcessCallerScope.Enter();
        var resolved = await ResolveHostAsync(target, call, cancellationToken).ConfigureAwait(false);
        using var streamHop = Hop(target);
        if (beforeStream is not null) { await beforeStream(target, call).ConfigureAwait(false); }
        await foreach (var item in resolved.Host.Stream(Stamped(call), cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false)) { yield return item; }
    }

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

    private RuntimeInvocation Stamped(RuntimeInvocation call)
        => string.Equals(call.Behavior, _behavior, StringComparison.Ordinal) ? call : call with { Behavior = _behavior };

    private IDisposable? Hop(NeuronId target)
    {
        if (_explicitCaller is { } explicitCaller)
        {
            var scope = asKernel ? Caller.OfKernel(target.Brain) : explicitCaller;
            return _callers.Enter(scope.Hop(via: caller ?? scope.Via, inside: scope.Inside || caller is not null, component: null, from: caller, fromClass: callerClass));
        }

        var current = asKernel ? Caller.OfKernel(target.Brain) : _callers.Current;
        var inside = caller is not null || (current?.Inside ?? false) || (current?.Actor is Actor.Kernel or Actor.Scheduler or Actor.Module);
        var resolvedClass = callerClass ?? (caller is { } id && types is not null && types.TryGet(id.Type, out var c) ? c : null);
        var component = resolvedClass is not null ? ComponentRegistry.Of(resolvedClass) : null;
        return _callers.Enter(current?.Hop(via: caller ?? current.Via, inside: inside, component: component, from: caller, fromClass: resolvedClass));
    }
}
