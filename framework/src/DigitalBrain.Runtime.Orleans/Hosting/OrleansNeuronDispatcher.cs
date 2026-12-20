using System.Text.Json;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public readonly record struct ResolvedNeuronHost(INeuronHost Host, Type? NeuronClass);

public sealed class OrleansNeuronDispatcher(IGrainFactory grains, IHostedNeuronTypes? types = null)
{
    private readonly IGrainFactory _grains = grains ?? throw new ArgumentNullException(nameof(grains));
    private readonly IHostedNeuronTypes? _types = types;

    public ValueTask<ResolvedNeuronHost> ResolveAsync(
        NeuronId target,
        bool requireHosted = false,
        Func<string, string?>? localHostTypeLookup = null,
        bool continueOnCapturedContext = false,
        CancellationToken cancellationToken = default)
    {
        var key = target.ToString();
        if (_types is not null)
        {
            if (_types.TryGetNeuronClass(target.Type, out var neuronClass) && neuronClass is not null)
            {
                return ValueTask.FromResult(new ResolvedNeuronHost(_grains.GetGrain<INeuronHost>(GrainId.Create(HostGrainTypeOf(neuronClass), key)), neuronClass));
            }

            if (!requireHosted)
            {
                return ValueTask.FromResult(new ResolvedNeuronHost(_grains.GetGrain<INeuronHost>(GrainId.Create(NeuronTypeRegistry.AffineGrainType, key)), null));
            }
        }

        return localHostTypeLookup?.Invoke(target.Type) is { } localHostType
            ? ValueTask.FromResult(new ResolvedNeuronHost(_grains.GetGrain<INeuronHost>(GrainId.Create(localHostType, key)), null))
            : ResolveFromCatalogAsync(target.Type, key, requireHosted, continueOnCapturedContext, cancellationToken);
    }

    public static string HostGrainTypeOf(Type neuronClass) => NeuronTypeRegistry.GrainTypeOf(NeuronTypeRegistry.PolicyOf(neuronClass));

    public ResolvedNeuronHost ResolveFixedHost(NeuronId target, string hostType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostType);
        Type? neuronClass = null;
        _ = _types?.TryGetNeuronClass(target.Type, out neuronClass);
        return new ResolvedNeuronHost(_grains.GetGrain<INeuronHost>(GrainId.Create(hostType, target.ToString())), neuronClass);
    }

    public static async Task<JsonElement?> InvokeAsync(
        ResolvedNeuronHost resolved,
        RuntimeInvocation call,
        bool continueOnCapturedContext = false,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var interleaved = await IsInterleavedAsync(resolved, call, continueOnCapturedContext, cancellationToken).ConfigureAwait(continueOnCapturedContext);
        var previousTimeout = timeout is not null ? RequestContext.Get("digitalbrain.call-timeout-ms") : null;
        if (timeout is { } t) { RequestContext.Set("digitalbrain.call-timeout-ms", (long)t.TotalMilliseconds); }
        try
        {
            var result = await (interleaved
                ? resolved.Host.InvokeInterleaved(call, cancellationToken)
                : resolved.Host.Invoke(call, cancellationToken)).ConfigureAwait(false);
            return UnwrapOutcome(result);
        }
        finally
        {
            if (timeout is not null)
            {
                if (previousTimeout is null) { RequestContext.Remove("digitalbrain.call-timeout-ms"); }
                else { RequestContext.Set("digitalbrain.call-timeout-ms", previousTimeout); }
            }
        }
    }

    public static async Task PostAsync(
        ResolvedNeuronHost resolved,
        RuntimeInvocation call,
        bool continueOnCapturedContext = false)
    {
        var interleaved = await IsInterleavedAsync(resolved, call, continueOnCapturedContext, CancellationToken.None).ConfigureAwait(continueOnCapturedContext);
        await (interleaved
            ? resolved.Host.PostInterleaved(call)
            : resolved.Host.Post(call)).ConfigureAwait(false);
    }

    private static ValueTask<bool> IsInterleavedAsync(
        ResolvedNeuronHost resolved,
        RuntimeInvocation call,
        bool continueOnCapturedContext,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (resolved.NeuronClass is { } neuronClass)
        {
            return ValueTask.FromResult(CallPolicy.MayInterleave(neuronClass, NeuronHostGrainBase.Bind(neuronClass, call), call));
        }

        if (call.DeclaredInterleaved == true)
        {
            return ValueTask.FromResult(true);
        }

        _ = continueOnCapturedContext;
        return new ValueTask<bool>(ct.CanBeCanceled ? resolved.Host.IsInterleaved(call).WaitAsync(ct) : resolved.Host.IsInterleaved(call));
    }

    private static JsonElement? UnwrapOutcome(JsonElement? result)
    {
        if (result is { ValueKind: JsonValueKind.Object } obj
            && obj.TryGetProperty("_digitalBrainOutcome", out var kindProp)
            && kindProp.ValueKind == JsonValueKind.String)
        {
            var message = obj.TryGetProperty("message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String
                ? msgProp.GetString() ?? string.Empty
                : string.Empty;
            switch (kindProp.GetString())
            {
                case "AccessDenied":
                    throw new UnauthorizedAccessException(message);
                case "Cancelled":
                    throw new OperationCanceledException(message);
            }
        }
        return result;
    }

    public async Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(call);
        return await InvokeAsync(await ResolveAsync(target, cancellationToken: cancellationToken).ConfigureAwait(false), call, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task PostAsync(NeuronId target, RuntimeInvocation call)
    {
        ArgumentNullException.ThrowIfNull(call);
        await PostAsync(await ResolveAsync(target, cancellationToken: CancellationToken.None).ConfigureAwait(false), call).ConfigureAwait(false);
    }

    private async ValueTask<ResolvedNeuronHost> ResolveFromCatalogAsync(
        string neuronType,
        string key,
        bool requireHosted,
        bool continueOnCapturedContext,
        CancellationToken cancellationToken)
    {
        var grainType = await _grains.GetGrain<INeuronHostCatalog>("/").HostType(neuronType).WaitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext)
            ?? (requireHosted ? throw new InvalidOperationException($"No neuron class is hosted for type '{neuronType}'.") : NeuronTypeRegistry.AffineGrainType);
        return new ResolvedNeuronHost(_grains.GetGrain<INeuronHost>(GrainId.Create(grainType, key)), null);
    }
}
