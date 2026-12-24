using System.Collections.Concurrent;
using DigitalBrain.Engine;
using IntoChat.Access;
using IntoChat.Host.Runtime;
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

    public static async Task DispatchAsThreadHostAsync(
        IServiceProvider? services,
        NeuronId threadNeuronId,
        Signal signal,
        CancellationToken ct = default)
    {
        using var scope = EnterThreadHost(services, threadNeuronId);
        _ = await DispatchAsync(services, threadNeuronId, signal, ct).ConfigureAwait(false);
    }

    public static async Task<TReply> AskAsThreadHostAsync<TReply>(
        IServiceProvider? services,
        NeuronId threadNeuronId,
        Signal request,
        CancellationToken ct = default)
        where TReply : Signal
    {
        using var scope = EnterThreadHost(services, threadNeuronId);
        return await AskNeuronAsync<TReply>(services, threadNeuronId, request, ct).ConfigureAwait(false);
    }

    public static void DispatchDetached(IServiceProvider? services, NeuronId from, Type? fromClass, NeuronId target, Signal signal)
    {
        if (services is null) { return; }
        var ambient = services.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance;
        var carrier = ambient as ICallerCarrier ?? OrleansCallerAmbient.Instance;
        var caller = ambient.Current ?? OrleansCallerAmbient.Instance.Current;
        _ = Task.Run(async () =>
        {
            try
            {
                using var restoreCaller = caller is not null ? carrier.Enter(caller) : null;
                using var hop = EnterHop(services, from, fromClass);
                _ = await DispatchAsync(services, target, signal).ConfigureAwait(false);
            }
            catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or TimeoutException or IOException or Orleans.Runtime.OrleansException)
            {
                System.Diagnostics.Trace.TraceWarning("Detached signal dispatch to {0} failed: {1}", target, error.Message);
            }
        });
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

    public static Caller? CurrentCaller(IServiceProvider? services)
        => (services?.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance).Current;

    private static IDisposable? EnterThreadHost(IServiceProvider? services, NeuronId threadNeuronId)
    {
        var edge = services?.GetService<CallerAuthority>();
        if (edge is not null)
        {
            return edge.Enter(edge.Kernel(threadNeuronId.Brain));
        }

        var ambient = services?.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance;
        var carrier = ambient as ICallerCarrier ?? OrleansCallerAmbient.Instance;
        return carrier.Enter(Caller.OfKernel(threadNeuronId.Brain, via: threadNeuronId));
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
            if (!local.TryGetMountedNeuron(target, out _))
            {
                try { await local.MountAsync(hosted, ct); }
                catch (InvalidOperationException) when (local.TryGetMountedNeuron(target, out _)) { }
            }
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
            "IntoChat.Rules.RuleViolationException" or nameof(IntoChat.Rules.RuleViolationException)
                => new IntoChat.Rules.RuleViolationException(new IntoChat.Rules.Rejected("voiced", ["person-only"], [faulted.Message])),
            _ => new InvalidOperationException(faulted.Message),
        };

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
