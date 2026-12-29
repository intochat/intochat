using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Capabilities.Storage;
using IntoChat.Kernel;
using IntoChat.Operations;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Host.Runtime;

internal static class HostOperationsHosting
{
    public static void AddHostOperationsAndSynapses(this IServiceCollection services)
    {
        services.TryAddSingleton<StorageWriteHandler>(static sp =>
            new StorageWriteHandler(sp.GetRequiredService<IStorageOwnerSource>()));
        services.TryAddSingleton<OperationHandlers>(static sp =>
        {
            var handlers = new OperationHandlers();
            handlers.Register(sp.GetRequiredService<StorageWriteHandler>());
            return handlers;
        });

        services.TryAddSingleton<HostOperationsService>();
        services.TryAddSingleton<IOperations>(static sp => sp.GetRequiredService<HostOperationsService>());
        services.TryAddSingleton<IOperationsQuery>(static sp => sp.GetRequiredService<HostOperationsService>());

        services.TryAddSingleton<ISignalHistory, HostEmptySignalHistory>();
        services.TryAddSingleton<HostInMemoryHeldSynapses>();
        services.TryAddSingleton<IHeldSynapses>(static sp => sp.GetRequiredService<HostInMemoryHeldSynapses>());
    }

    private sealed class HostEmptySignalHistory : ISignalHistory
    {
        private static readonly Task<SignalPage> Empty = Task.FromResult(new SignalPage(0, 0, []));

        public Task<SignalPage> Read(NeuronId publisher, long since, int limit, CancellationToken ct) => Empty;
        public Task<SignalPage> Read(long since, int limit, CancellationToken ct) => Empty;
        public Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct) => Empty;
    }

    private sealed class HostOperationsService(
        IServiceProvider services,
        ICallerAmbient callers,
        TimeProvider? clock = null) : IOperations, IOperationsQuery
    {
        private static readonly BrainId DefaultOwnerBrain = new("owner");
        private readonly ConcurrentDictionary<OperationId, InMemoryOperation> _ops = new();

        public async Task<IOperation> Start(OperationPlan plan, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(plan);
            var id = new OperationId("op-" + Guid.NewGuid().ToString("N"));
            var brain = callers.Current?.Brain is { IsEmpty: false } active ? active : DefaultOwnerBrain;
            var op = new InMemoryOperation(id, plan.GetType().Name, "host", (clock ?? TimeProvider.System).GetUtcNow());
            _ops[id] = op;

            if (services.GetService<OperationHandlers>()?.Find(plan.GetType()) is { } execution)
            {
                var scope = new OperationScope(brain, "host", services, null, this);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var result = await execution.Run(plan, op, scope, op.Cancellation).ConfigureAwait(false);
                        await op.Complete(result).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        await op.Complete(new OperationResult.Failed("operation-failed", ex.Message)).ConfigureAwait(false);
                    }
                }, CancellationToken.None);
            }

            await Task.CompletedTask;
            return op;
        }

        public Task Cancel(OperationId id, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (_ops.TryGetValue(id, out var op))
            {
                op.Cancel();
            }

            return Task.CompletedTask;
        }

        public Task<OperationView?> Read(OperationId id, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(_ops.TryGetValue(id, out var op) ? op.ToView() : null);
        }

        private sealed class InMemoryOperation(OperationId id, string kind, string origin, DateTimeOffset started) : IOperation
        {
            private readonly CancellationTokenSource _cts = new();
            private double _fraction;
            private OperationResult? _result;

            public OperationId Id => id;
            public CancellationToken Cancellation => _cts.Token;

            public ValueTask Report(double fraction)
            {
                _fraction = Math.Clamp(fraction, 0d, 1d);
                return ValueTask.CompletedTask;
            }

            public ValueTask Complete(OperationResult result)
            {
                _result ??= result;
                _fraction = 1d;
                return ValueTask.CompletedTask;
            }

            public void Cancel() => _cts.Cancel();

            public OperationView ToView()
                => new(id, kind, origin, _fraction, _result, started, null, _result is null ? OperationPhase.Running : OperationPhase.Completed, null);
        }
    }
}
