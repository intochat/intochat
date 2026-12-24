using System.Collections.Concurrent;
using DigitalBrain.Engine;
using IntoChat.Access;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Conversations;

internal static class ChatRuntimeDispatcher
{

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

    public static IDisposable? EnterHop(IServiceProvider? services, NeuronId from, Type? fromClass)
    {
        _ = fromClass;
        var edge = services?.GetService<CallerAuthority>();
        return edge?.Enter(edge.Kernel(from.Brain));
    }

    public static Caller? CurrentCaller(IServiceProvider? services)
        => services?.GetService<ICallerAmbient>()?.Current;

    private static IDisposable? EnterThreadHost(IServiceProvider? services, NeuronId threadNeuronId)
    {
        var edge = services?.GetService<CallerAuthority>();
        return edge?.Enter(edge.Kernel(threadNeuronId.Brain));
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

    private static Task EnsureLocalMountedIfNeededAsync(
        IServiceProvider services,
        INeuronRuntime runtime,
        NeuronId target,
        CancellationToken ct)
    {
        _ = services;
        _ = runtime;
        _ = target;
        _ = ct;
        return Task.CompletedTask;
    }

    private static async Task PublishAndCheckFailureAsync(
        IServiceProvider services,
        NeuronId target,
        IReadOnlyList<Signal> returned,
        CancellationToken ct)
    {
        var stream = services.GetService<ISignalStream>();
        for (var i = 0; i < returned.Count; i++)
        {
            var sig = returned[i];
            if (sig is ChatOperationFaulted faulted)
            {
                Rethrow(faulted);
            }

            if (stream is not null)
            {
                var impulse = new Impulse<Signal>(CauseHasher.FromSignal(sig), target, sig);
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
