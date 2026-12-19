using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Scripting;

namespace DigitalBrain.Testing;

internal sealed class CallerSink(TestOS os, NeuronId? caller) : IInvocationSink
{
    public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        if (os.ActivityTap is not { IsEnabled: true } tap)
        {
            return await DispatchInvokeAsync(target, call, cancellationToken).ConfigureAwait(false);
        }
        return await RecordWithTapAsync(tap, target, call, () => DispatchInvokeAsync(target, call, cancellationToken)).ConfigureAwait(false);
    }

    public async Task Post(NeuronId target, RuntimeInvocation call)
    {
        if (os.ActivityTap is not { IsEnabled: true } tap)
        {
            await DispatchPostAsync(target, call).ConfigureAwait(false);
            return;
        }
        _ = await RecordWithTapAsync(tap, target, call, async () =>
        {
            await DispatchPostAsync(target, call).ConfigureAwait(false);
            return 0;
        }).ConfigureAwait(false);
    }

    public IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        => StreamInternal(target, call, cancellationToken);

    private async Task<JsonElement?> DispatchInvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        using var frame = Hop();
        if (os.Transport is { } transport && transport.IsRemote(target.Brain))
        {
            return await transport.InvokeRemoteAsync(target, Stamp(call), cancellationToken).ConfigureAwait(false);
        }
        var host = await os.HostAsync(target).ConfigureAwait(false);
        return await host.Invoke(Stamp(call), cancellationToken).ConfigureAwait(false);
    }

    private async Task DispatchPostAsync(NeuronId target, RuntimeInvocation call)
    {
        using var frame = Hop();
        if (os.Transport is { } transport && transport.IsRemote(target.Brain))
        {
            await transport.PostRemoteAsync(target, Stamp(call)).ConfigureAwait(false);
            return;
        }
        var host = await os.HostAsync(target).ConfigureAwait(false);
        await host.Post(Stamp(call)).ConfigureAwait(false);
    }

    private async Task<T> RecordWithTapAsync<T>(IBrainActivityTap tap, NeuronId target, RuntimeInvocation call, Func<Task<T>> action)
    {
        var sourceNeuron = caller ?? TestCallerAmbient.Instance.Current?.Via;
        var traceId = TestCause.Stamp().TraceId;
        var start = Stopwatch.GetTimestamp();
        try
        {
            var result = await action().ConfigureAwait(false);
            RecordTap(tap, target, sourceNeuron, call, traceId, start, isError: false);
            return result;
        }
        catch
        {
            RecordTap(tap, target, sourceNeuron, call, traceId, start, isError: true);
            throw;
        }
    }

    private void RecordTap(IBrainActivityTap tap, NeuronId target, NeuronId? sourceNeuron, RuntimeInvocation call, string traceId, long start, bool isError)
        => tap.Record(new BrainActivityEvent(
            BrainActivityKind.NeuronInvoke,
            target.Brain,
            sourceNeuron,
            target,
            call.Contract,
            call.Method,
            traceId,
            (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
            IsError: isError,
            os.Clock.GetUtcNow()));

    private async IAsyncEnumerable<JsonElement> StreamInternal(NeuronId target, RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var frame = Hop();
        var host = await os.HostAsync(target).ConfigureAwait(false);
        await foreach (var item in host.Stream(Stamp(call), cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    private IDisposable Hop()
    {
        var current = TestCallerAmbient.Instance.Current;
        var inside = caller is not null || (current?.Inside ?? false) || (current?.Actor is Actor.Kernel or Actor.Scheduler or Actor.Module);
        var callerClass = caller is { } id ? os.ClassOf(id.Type) : null;
        var component = callerClass is not null ? ComponentRegistry.Of(callerClass) : null;
        return TestCallerAmbient.Instance.Enter(current?.Hop(via: caller ?? current.Via, inside: inside, component: component, from: caller, fromClass: callerClass));
    }

    private RuntimeInvocation Stamp(RuntimeInvocation call) => call with { Behavior = caller?.ToString() ?? string.Empty };
}

internal sealed class TestNeuronProxies(TestOS os) : INeuronProxies
{
    public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
}

internal sealed class TestScriptRunnerFallback(IServiceProvider inner) : IServiceProvider
{
    public object? GetService(Type serviceType)
        => inner.GetService(serviceType)
           ?? (serviceType == typeof(ISimulatedScriptRunner)
               ? SimulationScriptRunner.Instance
               : null);
}
