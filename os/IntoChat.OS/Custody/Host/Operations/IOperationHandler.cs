using System.Collections.Concurrent;
using IntoChat.Confirmation;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.Tools.Confirmation;

namespace IntoChat.Operations;

public sealed record OperationScope(
    BrainId Brain,
    string Origin,
    IServiceProvider Services,
    string? Guard,
    IOperationsQuery Operations);

public sealed record OperationApproval(
    ConfirmationRequest Question,
    string? Guard = null);

public interface IOperationHandler<in TPlan> where TPlan : OperationPlan
{
    Task<OperationApproval?> Describe(TPlan plan, OperationScope scope, CancellationToken ct);

    Task<OperationResult> Run(TPlan plan, IOperation operation, OperationScope scope, CancellationToken ct);
}

public interface IOperationExecution
{
    Task<OperationApproval?> Describe(OperationPlan plan, OperationScope scope, CancellationToken ct);

    Task<OperationResult> Run(OperationPlan plan, IOperation operation, OperationScope scope, CancellationToken ct);

    OperationPlan Deserialize(string planJson);
}

public sealed class OperationHandlers
{
    private readonly ConcurrentDictionary<Type, IOperationExecution> _byType = new();
    private readonly ConcurrentDictionary<string, IOperationExecution> _byKind = new(StringComparer.Ordinal);

    public OperationHandlers Register<TPlan>(IOperationHandler<TPlan> handler) where TPlan : OperationPlan
    {
        ArgumentNullException.ThrowIfNull(handler);
        var exec = new TypedExecution<TPlan>(handler);
        _byType[typeof(TPlan)] = exec;
        _byKind[typeof(TPlan).Name] = exec;
        return this;
    }

    public IOperationExecution? Find(Type planType)
    {
        ArgumentNullException.ThrowIfNull(planType);
        return _byType.TryGetValue(planType, out var execution) ? execution : null;
    }

    public IOperationExecution? Find(string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        return _byKind.TryGetValue(kind, out var execution) ? execution : null;
    }

    private sealed class TypedExecution<TPlan>(IOperationHandler<TPlan> handler) : IOperationExecution
        where TPlan : OperationPlan
    {
        public Task<OperationApproval?> Describe(OperationPlan plan, OperationScope scope, CancellationToken ct) =>
            handler.Describe((TPlan)plan, scope, ct);

        public Task<OperationResult> Run(OperationPlan plan, IOperation operation, OperationScope scope, CancellationToken ct) =>
            handler.Run((TPlan)plan, operation, scope, ct);

        public OperationPlan Deserialize(string planJson) =>
            (TPlan)RuntimeProtocol.Deserialize(System.Text.Encoding.UTF8.GetBytes(planJson), typeof(TPlan))!;
    }
}
