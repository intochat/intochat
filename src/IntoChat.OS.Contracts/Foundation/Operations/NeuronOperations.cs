using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Operations;

public sealed partial class NeuronOperationsQuery(IServiceProvider services, BrainId brain) : IOperationsQuery
{
    public async Task<OperationView?> Read(OperationId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var state = await ResolveNeuron(services, brain, id).Get().ConfigureAwait(false);
        return state is null
            ? null
            : new OperationView(new(state.Id), state.Kind, state.Origin, state.Fraction, state.Result, state.Started, state.TraceId, state.Phase, state.ApprovalPlanId);
    }

    internal static IOperationNeuron ResolveNeuron(IServiceProvider services, BrainId brain, OperationId id)
    {
        var proxies = services.GetService(typeof(INeuronProxies)) as INeuronProxies;
        return proxies?.Get<IOperationNeuron>(new NeuronId(brain, OperationNeuron.NeuronType, id.Value))
            ?? throw new InvalidOperationException("No INeuronProxies registered to resolve IOperationNeuron.");
    }
}

public sealed partial class NeuronOperations(IServiceProvider services, BrainId brain, string origin, ILogger<NeuronOperations>? logger = null)
    : IOperations, IOperationsQuery, IOperationReconciliation
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<NeuronOperations>.Instance;

    private OperationRegistry Registry => (services.GetService(typeof(OperationRegistry)) as OperationRegistry)
        ?? throw new InvalidOperationException("OperationRegistry is required in services.");

    public async Task<IOperation> Start(OperationPlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var time = (services.GetService(typeof(TimeProvider)) as TimeProvider) ?? TimeProvider.System;
        var id = new OperationId("op-" + Guid.NewGuid().ToString("N"));
        var initial = BuildInitialState(id, plan, time.GetUtcNow());
        var neuron = NeuronOperationsQuery.ResolveNeuron(services, brain, id);
        await neuron.Begin(initial).ConfigureAwait(false);
        OperationPlanRegistry.Register(id.Value, plan);
        var execution = (services.GetService(typeof(OperationHandlers)) as OperationHandlers)?.Find(plan.GetType());
        var handle = new OperationHandle(id, brain, neuron, time, Registry, driven: execution is not null, _logger);
        Registry.Add(handle);
        var approval = execution is not null ? await execution.Describe(plan, new OperationScope(brain, origin, services, null, this), ct).ConfigureAwait(false) : null;
        await neuron.Prepared(approval).ConfigureAwait(false);
        return handle;
    }

    private OperationState BuildInitialState(OperationId id, OperationPlan plan, DateTimeOffset now)
    {
        long? length = plan.Payload is { } payload ? payload.Length : null;
        var hash = plan.Payload is { } p ? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(p.Span)) : null;
        var persisted = plan.Persisted();
        var json = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(persisted, persisted.GetType()));
        var driverLifetime = (services.GetService(typeof(IOperationDriverLifetime)) as IOperationDriverLifetime)?.Capture();
        var traceId = TraceContext.Current?.TraceId is { Length: > 0 } current ? current : Activity.Current?.TraceId.ToHexString();
        return new OperationState(
            id.Value, brain.Value, origin, plan.GetType().Name, json, length, hash, OperationPhase.Running,
            false, 0d, null, now, now, Driver: driverLifetime, DriverLifetime: driverLifetime, TraceId: traceId)
        {
            Payload = plan.Payload is { Length: > 0 and <= OperationState.MaxPersistedPayloadBytes } kept ? kept.ToArray() : null,
        };
    }

    public async Task Cancel(OperationId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Registry.TryGet(id, out var handle)) { await handle.RequestCancel().ConfigureAwait(false); }
        var neuron = NeuronOperationsQuery.ResolveNeuron(services, brain, id);
        if (!await neuron.RequestCancel().ConfigureAwait(false) && !Registry.TryGet(id, out _))
        {
            if (await neuron.Get().ConfigureAwait(false) is null) { throw new KeyNotFoundException($"No operation {id} in brain {brain}."); }
        }
    }

    public Task<OperationView?> Read(OperationId id, CancellationToken ct) => new NeuronOperationsQuery(services, brain).Read(id, ct);

    public Task Reconcile(OperationId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return NeuronOperationsQuery.ResolveNeuron(services, brain, id).Reconcile();
    }
}
