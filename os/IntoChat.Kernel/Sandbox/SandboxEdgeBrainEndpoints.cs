using System.Globalization;
using System.Reflection;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Invocation;
using IntoChat.Sandbox;
using IntoChat.Sandbox.Wire;
using Microsoft.AspNetCore.Mvc;

namespace IntoChat.Kernel.Sandbox;

internal static partial class SandboxEdgeEndpoints
{
    private static void MapBrainEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/brain/synapses", HandleGetSynapsesAsync);
        group.MapPost("/brain/synapses", HandleConnectSynapseAsync);
        group.MapDelete("/brain/synapses/{synapseId}", HandleDisconnectSynapseAsync);
        group.MapPost("/brain/send", HandleBrainSendAsync);
        group.MapPost("/brain/ask", HandleBrainAskAsync);
        group.MapPost("/brain/propagate", HandleBrainPropagateAsync);
        group.MapPost("/brain/learn", HandleBrainLearnAsync);
    }

    private static async Task<IResult> HandleGetSynapsesAsync(
        HttpRequest httpRequest, [FromServices] AppTokenService tokens, [FromServices] IServiceProvider services, CancellationToken ct)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity)) { return Results.Unauthorized(); }
        var brain = await OpenBrainAsync(identity.BrainId, services, ct).ConfigureAwait(false);
        var wire = (await brain.GetSynapsesAsync(ct).ConfigureAwait(false)).Select(ToSynapseWire).ToArray();
        return Results.Json(wire, SandboxWireJsonContext.Default.SandboxSynapseWireArray);
    }

    private static async Task<IResult> HandleConnectSynapseAsync(
        HttpRequest httpRequest, SandboxSynapseWire request, [FromServices] AppTokenService tokens, [FromServices] IServiceProvider services, CancellationToken ct)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity)) { return Results.Unauthorized(); }
        if (!TryScopeKnowledgeId(identity, request.KnowledgeId, out var scopedKnowledge)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        var brain = await OpenBrainAsync(identity.BrainId, services, ct).ConfigureAwait(false);
        var synapse = FromSynapseWire(brain.Id, request with { KnowledgeId = scopedKnowledge });
        await brain.ConnectAsync(synapse, ct).ConfigureAwait(false);
        return Results.Json(ToSynapseWire(synapse), SandboxWireJsonContext.Default.SandboxSynapseWire);
    }

    private static async Task<IResult> HandleDisconnectSynapseAsync(
        HttpRequest httpRequest, string synapseId, [FromServices] AppTokenService tokens, [FromServices] IServiceProvider services, CancellationToken ct)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity)) { return Results.Unauthorized(); }
        var brain = await OpenBrainAsync(identity.BrainId, services, ct).ConfigureAwait(false);
        if (!await CanDisconnectSynapseAsync(identity, brain, synapseId, ct).ConfigureAwait(false)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        await brain.DisconnectAsync(new SynapseId(synapseId), ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> HandleBrainSendAsync(
        HttpRequest httpRequest, SandboxSignalRequest request, [FromServices] AppTokenService tokens, [FromServices] IServiceProvider services, CancellationToken ct)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity)) { return Results.Unauthorized(); }
        if (!SandboxHopPolicy.TryAdvanceHop(request.HopCount, out _, out var hopError))
        {
            return Results.UnprocessableEntity(new EdgeStreamError(hopError!));
        }

        if (!TryDecodeSignal(request.SignalName, request.PayloadJson, out var signal))
        {
            return Results.UnprocessableEntity(new EdgeStreamError($"Unknown signal '{request.SignalName}'."));
        }

        var brain = await OpenBrainAsync(identity.BrainId, services, ct).ConfigureAwait(false);
        var cause = await brain.SendAsync(signal, ct).ConfigureAwait(false);
        return Results.Json(new SandboxSignalAckWire(true, request.SignalName, cause.ToString()), SandboxWireJsonContext.Default.SandboxSignalAckWire);
    }

    private static async Task<IResult> HandleBrainAskAsync(
        HttpRequest httpRequest, SandboxAskWireRequest request, [FromServices] AppTokenService tokens, [FromServices] IServiceProvider services, CancellationToken ct)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity)) { return Results.Unauthorized(); }
        if (!TryDecodeSignal(request.RequestSignalName, request.RequestPayloadJson, out var signal))
        {
            return Results.UnprocessableEntity(new EdgeStreamError($"Unknown signal '{request.RequestSignalName}'."));
        }

        var replyType = ResolveSignalType(request.ExpectedReplySignalName);
        if (replyType is null) { return Results.UnprocessableEntity(new EdgeStreamError($"Unknown reply signal '{request.ExpectedReplySignalName}'.")); }
        var brain = await OpenBrainAsync(identity.BrainId, services, ct).ConfigureAwait(false);
        await foreach (var impulse in brain.PropagateAsync(signal, ct).WithCancellation(ct))
        {
            if (replyType.IsInstanceOfType(impulse.Signal)) { return Results.Json(ToImpulseWire(impulse), SandboxWireJsonContext.Default.SandboxImpulseWire); }
        }

        return Results.NotFound(new EdgeStreamError($"No reply of type '{request.ExpectedReplySignalName}' was produced."));
    }

    private static async Task<IResult> HandleBrainPropagateAsync(
        HttpRequest httpRequest, SandboxSignalRequest request, [FromServices] AppTokenService tokens, [FromServices] IServiceProvider services, CancellationToken ct)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity)) { return Results.Unauthorized(); }
        if (!SandboxHopPolicy.TryAdvanceHop(request.HopCount, out _, out var hopError))
        {
            return Results.UnprocessableEntity(new EdgeStreamError(hopError!));
        }

        if (!TryDecodeSignal(request.SignalName, request.PayloadJson, out var signal))
        {
            return Results.UnprocessableEntity(new EdgeStreamError($"Unknown signal '{request.SignalName}'."));
        }

        var brain = await OpenBrainAsync(identity.BrainId, services, ct).ConfigureAwait(false);
        var impulses = new List<SandboxImpulseWire>();
        await foreach (var impulse in brain.PropagateAsync(signal, ct).WithCancellation(ct)) { impulses.Add(ToImpulseWire(impulse)); }
        return Results.Json(impulses.ToArray(), SandboxWireJsonContext.Default.SandboxImpulseWireArray);
    }

    private static async Task<IResult> HandleBrainLearnAsync(
        HttpRequest httpRequest, SandboxLearnWireRequest request, [FromServices] AppTokenService tokens, [FromServices] IServiceProvider services, CancellationToken ct)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity)) { return Results.Unauthorized(); }
        var brain = await OpenBrainAsync(identity.BrainId, services, ct).ConfigureAwait(false);
        await brain.LearnAsync(CauseId.Parse(request.CauseId, CultureInfo.InvariantCulture), new Outcome(request.Valence), ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<CauseId> TrySendToOrleansBrainAsync(
        string brainId, string signalName, string payloadJson, IServiceProvider services, CancellationToken ct)
    {
        if (services.GetService<OrleansBrainFactory>() is null || !TryDecodeSignal(signalName, payloadJson, out var signal)) { return CauseId.New(); }
        var brain = await OpenBrainAsync(brainId, services, ct).ConfigureAwait(false);
        return await brain.SendAsync(signal, ct).ConfigureAwait(false);
    }

    internal static BrainId ParseBrainId(string brainId)
        => brainId is ['@', .. var sys] ? BrainId.System(sys) : new BrainId(brainId);

    internal static NeuronTarget BuildTarget(BrainId brain, string type, string? key)
        => string.IsNullOrWhiteSpace(type) || type == "*"
            ? NeuronTarget.All
            : string.IsNullOrWhiteSpace(key)
                ? NeuronTarget.OfType(type)
                : new NeuronId(brain, type, key);

    private static ValueTask<IBrain> OpenBrainAsync(string brainId, IServiceProvider services, CancellationToken ct)
    {
        var parsed = ParseBrainId(brainId);
        var factory = services.GetRequiredService<OrleansBrainFactory>();
        return factory.OpenBrainAsync(parsed, ct);
    }

    private static bool TryScopeKnowledgeId(VerifiedAppToken identity, string? requested, out string? scoped)
    {
        if (string.IsNullOrWhiteSpace(identity.AppKey)) { scoped = requested; return true; }
        if (string.IsNullOrWhiteSpace(requested)) { scoped = $"skill/{identity.AppKey}"; return true; }
        scoped = requested;
        return requested.StartsWith("skill/", StringComparison.Ordinal);
    }

    private static async Task<bool> CanDisconnectSynapseAsync(VerifiedAppToken identity, IBrain brain, string synapseId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(identity.AppKey)) { return true; }
        var synapses = await brain.GetSynapsesAsync(ct).ConfigureAwait(false);
        var existing = synapses.OfType<WeightedSynapse>().FirstOrDefault(s => string.Equals(s.Id.Value, synapseId, StringComparison.Ordinal));
        if (existing is null) { return true; }
        var kid = existing.Knowledge?.Value;
        return !string.IsNullOrWhiteSpace(kid)
            && kid.StartsWith("skill/", StringComparison.Ordinal)
            && string.Equals(kid, $"skill/{identity.AppKey}", StringComparison.Ordinal);
    }

    internal static SandboxSynapseWire ToSynapseWire(ISynapse synapse)
        => synapse is WeightedSynapse w
            ? new(w.Id.Value, w.Source.Type ?? "*", w.Source.Key, w.Target.Type ?? "*", w.Target.Key, w.BaseWeight, w.PersonalDelta, w.IsPlastic, w.SignalType, w.Knowledge?.Value)
            : new(synapse.Id.Value, synapse.Source.Type ?? "*", synapse.Source.Key, synapse.Target.Type ?? "*", synapse.Target.Key, 1f, 0f, false, null, null);

    internal static WeightedSynapse FromSynapseWire(BrainId brainId, SandboxSynapseWire wire)
    {
        var source = BuildTarget(brainId, wire.SourceType, wire.SourceKey);
        var target = BuildTarget(brainId, wire.TargetType, wire.TargetKey);
        var knowledge = string.IsNullOrWhiteSpace(wire.KnowledgeId) ? (KnowledgeId?)null : new KnowledgeId(wire.KnowledgeId);
        return new WeightedSynapse(new SynapseId(wire.Id), source, target, wire.BaseWeight, wire.PersonalDelta, wire.IsPlastic, wire.SignalType, knowledge);
    }

    internal static SandboxImpulseWire ToImpulseWire(Impulse<Signal> impulse)
    {
        var signalType = impulse.Signal.GetType();
        var signalName = signalType.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? SignalName.Of(impulse.Signal);
        var payloadJson = System.Text.Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(impulse.Signal, signalType));
        return new SandboxImpulseWire(impulse.Cause.ToString(), impulse.Source?.ToString(), signalName, payloadJson);
    }

    internal static bool TryDecodeSignal(string signalName, string payloadJson, out Signal signal)
    {
        signal = null!;
        var type = ResolveSignalType(signalName);
        if (type is null || RuntimeProtocol.Deserialize(System.Text.Encoding.UTF8.GetBytes(payloadJson), type) is not Signal decoded) { return false; }
        signal = decoded;
        return true;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Signal types in contract assemblies are preserved at compile time by OsAotPreservationGenerator.")]
    internal static Type? ResolveSignalType(string signalName)
    {
        if (string.IsNullOrWhiteSpace(signalName)) { return null; }
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.IsCollectible) { continue; }
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.OfType<Type>().ToArray(); }
            foreach (var t in types)
            {
                if (!t.IsClass || t.IsAbstract || !typeof(Signal).IsAssignableFrom(t)) { continue; }
                var alias = t.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias;
                if (string.Equals(alias, signalName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.FullName, signalName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.Name, signalName, StringComparison.OrdinalIgnoreCase))
                {
                    return t;
                }
            }
        }

        return null;
    }
}
