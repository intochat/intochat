using System.Diagnostics;
using DigitalBrain.Access;
using DigitalBrain.Identity;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Access;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public sealed class DigitalBrainCallFilter(IBrainActivityTap? activityTap = null, TimeProvider? time = null)
    : IIncomingGrainCallFilter, IOutgoingGrainCallFilter
{
    private const string ActivityIdKey = "digitalbrain.activity-id";
    private const string TraceparentKey = "traceparent";
    private static readonly string[] CallMethods =
    [
        nameof(INeuronHost.IsInterleaved), nameof(INeuronHost.Invoke), nameof(INeuronHost.InvokeInterleaved),
        nameof(INeuronHost.Post), nameof(INeuronHost.PostInterleaved),
    ];

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task Invoke(IIncomingGrainCallContext context)
    {
        var traceId = RequestContext.Get(ActivityIdKey) as string ?? RequestContext.Get(TraceparentKey) as string;
        using var startedActivity = !string.IsNullOrWhiteSpace(traceId) && Activity.Current is null
            ? new Activity("Orleans.GrainCall").SetParentId(traceId).Start()
            : null;

        ValidateCallerBrainBoundary(context);

        if (activityTap is { IsEnabled: true } tap && !OrleansInvocationSink.IsObservingHop && TryExtractHostCall(context, out var targetNeuron, out var runtimeCall))
        {
            await InvokeTappedAsync(context, tap, targetNeuron, runtimeCall, traceId).ConfigureAwait(true);
            return;
        }

        await context.Invoke().ConfigureAwait(true);
    }

    private static void ValidateCallerBrainBoundary(IIncomingGrainCallContext context)
    {
        if (OrleansCallerAmbient.Instance.Current is not { } caller) { return; }
        var targetType = context.TargetId.Type.ToString();
        if (targetType is null || !targetType.StartsWith("neuron", StringComparison.OrdinalIgnoreCase)) { return; }
        var targetKey = context.TargetId.Key.ToString();
        if (targetKey is null || !CompoundGrainKey.TryParse(targetKey, out var compound)) { return; }
        if (!string.Equals(compound.Brain.Value, caller.Brain.Value, StringComparison.Ordinal)
            && caller.Actor is not Actor.Kernel
            && !compound.Brain.IsSystem
            && !HostJudges(context, targetType))
        {
            throw Violation(caller.Brain.Value, compound.Brain.Value);
        }
    }

    private async Task InvokeTappedAsync(
        IIncomingGrainCallContext context, IBrainActivityTap tap, NeuronId targetNeuron, RuntimeInvocation runtimeCall, string? traceId)
    {
        var sourceNeuron = OrleansCallerAmbient.Instance.Current?.Via
            ?? (RequestContext.Get(HostNeuronContext.CallerKey) is string rawCaller && NeuronId.TryParse(rawCaller, out var parsedCaller) ? parsedCaller : null);
        var start = Stopwatch.GetTimestamp();
        try
        {
            await context.Invoke().ConfigureAwait(true);
            RecordTap(tap, targetNeuron, sourceNeuron, runtimeCall, traceId, start, isError: false);
        }
        catch
        {
            RecordTap(tap, targetNeuron, sourceNeuron, runtimeCall, traceId, start, isError: true);
            throw;
        }
    }

    private void RecordTap(
        IBrainActivityTap tap, NeuronId targetNeuron, NeuronId? sourceNeuron, RuntimeInvocation runtimeCall, string? traceId, long start, bool isError)
        => tap.Record(new BrainActivityEvent(
            BrainActivityKind.NeuronInvoke,
            targetNeuron.Brain,
            sourceNeuron,
            targetNeuron,
            runtimeCall.Contract,
            runtimeCall.Method,
            traceId ?? Activity.Current?.TraceId.ToString(),
            (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
            IsError: isError,
            _time.GetUtcNow()));

    private static bool TryExtractHostCall(IIncomingGrainCallContext context, out NeuronId target, out RuntimeInvocation call)
    {
        if (context.InterfaceMethod is { } method
            && method.DeclaringType == typeof(INeuronHost)
            && method.Name is nameof(INeuronHost.Invoke) or nameof(INeuronHost.InvokeInterleaved) or nameof(INeuronHost.Post) or nameof(INeuronHost.PostInterleaved)
            && context.Request.GetArgumentCount() > 0
            && context.Request.GetArgument(0) is RuntimeInvocation runtimeCall
            && NeuronId.TryParse(runtimeCall.Key, out target))
        {
            call = runtimeCall;
            return true;
        }

        target = default;
        call = null!;
        return false;
    }

    private static bool HostJudges(IIncomingGrainCallContext context, string targetType)
        => targetType.StartsWith("neuron.host", StringComparison.Ordinal)
            && context.InterfaceMethod is { } method
            && method.DeclaringType == typeof(INeuronHost)
            && Array.IndexOf(CallMethods, method.Name) >= 0;

    internal static UnauthorizedAccessException Violation(string callerBrain, string targetBrain)
        => new($"Cross-brain security violation: Caller in brain '{callerBrain}' cannot invoke grain in brain '{targetBrain}'.");

    public async Task Invoke(IOutgoingGrainCallContext context)
    {
        SiloOrigin.Stamp();
        if (RequestContext.Get(HostNeuronContext.CallerKey) is null && context.SourceId is { } sourceGrain)
        {
            RequestContext.Set(HostNeuronContext.CallerKey, sourceGrain.Key.ToString() ?? string.Empty);
        }
        if (Activity.Current?.Id is { } id)
        {
            RequestContext.Set(ActivityIdKey, id);
            RequestContext.Set(TraceparentKey, id);
        }
        await context.Invoke().ConfigureAwait(true);
    }
}
