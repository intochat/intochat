using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using DigitalBrain.Capabilities.Compute;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Compute;

public static class TraceRequestContext
{
    public const string RequestContextKey = "digitalbrain.trace";

    public static NeuronId OriginOf(string brainId, string osKey) => TraceContext.OriginOf(brainId, osKey);

    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "Registers the Orleans RequestContext bridge for TraceContext without runtime reflection.")]
    internal static void RegisterBridge()
        => TraceContext.RegisterRequestContextAccessor(RequestContext.Get, RequestContext.Set, RequestContext.Remove);
}

public sealed class TraceOutgoingFilter : IOutgoingGrainCallFilter
{
    public async Task Invoke(IOutgoingGrainCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (TraceContext.Current is { } trace && RequestContext.Get(TraceRequestContext.RequestContextKey) is null)
        {
            RequestContext.Set(TraceRequestContext.RequestContextKey, trace);
        }
        await context.Invoke().ConfigureAwait(false);
    }
}
