using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Engine;
using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Host.Runtime;
using IntoChat.Invocation;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Conversations;

internal sealed record AgentTurnRequest(
    string AgentHandle,
    string ConversationKey,
    string UserMessage,
    string? MessageId = null,
    bool IsWatchdogFallback = false,
    string? ModelId = null,
    string? OriginPersonAccount = null);

internal sealed record AgentTurnOutcome(
    bool Succeeded,
    string? ReplyMessageId = null,
    string? Error = null);

internal static class ChatRuntimeDispatcher
{
    private static readonly ConcurrentDictionary<NeuronId, SemaphoreSlim> LocalMounts = new();

    public static async Task<IReadOnlyList<Signal>> DispatchAsync(
        IServiceProvider? services,
        NeuronId target,
        Signal signal,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (services is null) { throw new InvalidOperationException("ChatRuntimeDispatcher requires an IServiceProvider."); }

        var runtime = ResolveRuntime(services);
        await EnsureLocalMountedIfNeededAsync(services, runtime, target, ct);
        var returned = await runtime.ExecuteAsync(target, new[] { signal }, ct);
        await PublishAndCheckFailureAsync(services, target, returned, ct);
        return returned;
    }

    public static async Task<TReply> AskNeuronAsync<TReply>(
        IServiceProvider? services,
        NeuronId target,
        Signal request,
        CancellationToken ct = default) where TReply : Signal
    {
        var returned = await DispatchAsync(services, target, request, ct);
        for (var i = 0; i < returned.Count; i++)
        {
            if (returned[i] is TReply typed) { return typed; }
        }

        throw new InvalidOperationException($"Neuron '{target}' did not emit '{typeof(TReply).Name}' for '{request.GetType().Name}'.");
    }

    public static IDisposable? EnterHop(IServiceProvider? services, NeuronId from, Type? fromClass)
    {
        var ambient = services?.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance;
        var carrier = ambient as ICallerCarrier ?? OrleansCallerAmbient.Instance;
        var current = ambient.Current ?? OrleansCallerAmbient.Instance.Current;
        var next = current is not null
            ? current.Hop(
                via: from,
                inside: true,
                software: from.Type.StartsWith("app.", StringComparison.Ordinal) && from.Type.Length > 4
                    ? new IntoChat.Software.SoftwareId("intochat", from.Type["app.".Length..])
                    : null,
                from: from,
                fromClass: fromClass)
            : Caller.OfKernel(from.Brain, via: from);
        return carrier.Enter(next);
    }

    private static INeuronRuntime ResolveRuntime(IServiceProvider services)
    {
        var runtime = services.GetService<INeuronRuntime>();
        if (runtime is not null && (services.GetService<Orleans.IGrainFactory>() is not null || runtime is InMemoryNeuronRuntime))
        {
            return runtime;
        }

        return services.GetRequiredService<InMemoryNeuronRuntime>();
    }

    private static async Task EnsureLocalMountedIfNeededAsync(
        IServiceProvider services,
        INeuronRuntime runtime,
        NeuronId target,
        CancellationToken ct)
    {
        if (runtime is not InMemoryNeuronRuntime local || local.TryGetMountedNeuron(target, out _)) { return; }

        var gate = LocalMounts.GetOrAdd(target, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (local.TryGetMountedNeuron(target, out _)) { return; }
            var catalog = services.GetRequiredService<OsNeuronTypeCatalog>();
            var clrType = catalog.ResolveClass(target.Type)
                ?? throw new InvalidOperationException($"Neuron type '{target.Type}' is not registered.");
            var hosted = catalog.CreateHostedNeuron(services, target, clrType);
            await local.MountAsync(hosted, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task PublishAndCheckFailureAsync(
        IServiceProvider services,
        NeuronId target,
        IReadOnlyList<Signal> returned,
        CancellationToken ct)
    {
        var stream = services.GetService<ISignalStream>();
        var held = services.GetService<IntoChat.Kernel.IHeldSynapses>();
        for (var i = 0; i < returned.Count; i++)
        {
            var sig = returned[i];
            if (sig is ChatOperationFaulted faulted)
            {
                Rethrow(faulted);
            }

            var impulse = new Impulse<Signal>(CauseId.New(), target, sig);
            if (held is HostInMemoryHeldSynapses hostHeld) { hostHeld.Record(target.Brain, impulse); }
            if (stream is not null)
            {
                await stream.PublishAsync(target.Brain, impulse, ct);
            }
        }
    }

    private static void Rethrow(ChatOperationFaulted faulted)
        => throw faulted.ErrorType switch
        {
            "System.UnauthorizedAccessException" or nameof(UnauthorizedAccessException)
                => new UnauthorizedAccessException(faulted.Message),
            "System.ArgumentNullException" or nameof(ArgumentNullException)
                => new ArgumentNullException(null, faulted.Message),
            "System.ArgumentOutOfRangeException" or nameof(ArgumentOutOfRangeException)
                => new ArgumentOutOfRangeException(null, faulted.Message),
            "System.ArgumentException" or nameof(ArgumentException)
                => new ArgumentException(faulted.Message),
            "System.Collections.Generic.KeyNotFoundException" or nameof(KeyNotFoundException)
                => new KeyNotFoundException(faulted.Message),
            "IntoChat.Units.ActivationRefusedException" or nameof(IntoChat.Units.ActivationRefusedException)
                => ReconstructRefused(faulted.Message),
            "IntoChat.Brains.ClaimRequiredException" or nameof(IntoChat.Brains.ClaimRequiredException)
                => ReconstructClaimRequired(faulted),
            "IntoChat.Rules.RuleViolationException" or nameof(IntoChat.Rules.RuleViolationException)
                => new IntoChat.Rules.RuleViolationException(new IntoChat.Rules.Rejected("voiced", ["person-only"], [faulted.Message])),
            _ => new InvalidOperationException(faulted.Message),
        };

    private static IntoChat.Brains.ClaimRequiredException ReconstructClaimRequired(ChatOperationFaulted faulted)
        => new(IntoChat.Brains.CapabilityDecision.RequireClaim(
            IntoChat.Brains.BrainCapability.AssistantTurn,
            faulted.Message,
            code: faulted.Code ?? IntoChat.Brains.CapabilityDecision.TrialTurnsExhaustedCode));

    private static IntoChat.Units.ActivationRefusedException ReconstructRefused(string message)
    {
        const string prefix = "The activation was refused: ";
        if (message.StartsWith(prefix, StringComparison.Ordinal) && message.EndsWith('.'))
        {
            var reason = message[prefix.Length..^1];
            if (!string.IsNullOrWhiteSpace(reason)) { return new IntoChat.Units.ActivationRefusedException(reason, message); }
        }

        return new IntoChat.Units.ActivationRefusedException(IntoChat.Units.ActivationRefusedException.Unspecified, message);
    }
}

[Signal("chat.internal.faulted")]
internal sealed record ChatOperationFaulted(string ErrorType, string Message, string? Code = null) : Signal;
