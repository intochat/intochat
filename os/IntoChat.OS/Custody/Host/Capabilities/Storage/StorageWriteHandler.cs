using System.Globalization;
using IntoChat.Operations;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;

namespace IntoChat.Capabilities.Storage;

public sealed class StorageWriteHandler(IStorageOwnerSource ownerSource, StorageWriteResult? writeResult = null) : IOperationHandler<WritePlan>
{
    private readonly IStorageOwnerSource _ownerSource = ownerSource ?? throw new ArgumentNullException(nameof(ownerSource));
    private readonly StorageWriteResult? _writeResult = writeResult;

    public async Task<OperationApproval?> Describe(WritePlan plan, OperationScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(scope);
        if (plan.DryRun) { return null; }
        var owner = _ownerSource.For(scope.Brain, scope.Origin);
        var question = await new StorageWriteRunner(new HandlerWriteCallbacks(_ownerSource, scope, _writeResult)).Confirmation(plan, ct).ConfigureAwait(false);
        if (!plan.RequiresPerson && !StorageConfirmation.IsDestructive(plan, crossConnection: false)) { return null; }
        var guard = plan.Source is { } item ? await Stamp(owner, item, ct).ConfigureAwait(false) : null;
        return new OperationApproval(question, guard);
    }

    public async Task<OperationResult> Run(WritePlan plan, IOperation operation, OperationScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(scope);

        var owner = _ownerSource.For(scope.Brain, scope.Origin);

        if (scope.Guard is { } approved && plan.Source is { } item)
        {
            var current = await Stamp(owner, item, ct).ConfigureAwait(false);
            if (!string.Equals(approved, current, StringComparison.Ordinal))
            {
                return new OperationResult.Failed("plan-invalid", "The item changed.");
            }
        }

        using var authorizer = (scope.Services.GetService(typeof(IStorageWriteAuthorizer)) as IStorageWriteAuthorizer)?.BeginApproved(scope.Brain, scope.Origin);
        var runner = new StorageWriteRunner(new HandlerWriteCallbacks(_ownerSource, scope, _writeResult));
        return await runner.Run(plan, operation).ConfigureAwait(false);
    }

    private static async Task<string?> Stamp(StorageOwner owner, ItemId item, CancellationToken ct)
    {
        try
        {
            var connection = await owner(item, ct).ConfigureAwait(false);
            var stat = await connection.Storage.Stat(item, ct).ConfigureAwait(false);
            return stat.Hash ?? stat.Modified?.UtcTicks.ToString(CultureInfo.InvariantCulture);
        }
        catch (StorageException)
        {
            return null;
        }
    }

    private static StorageWriteResult Awaited(OperationScope scope) => scope.Operations is { } query
        ? async (storage, id, ct) => (await OperationWait.For(query, id, ct).ConfigureAwait(false)).Result!
        : DefaultResult;

    private static Task<OperationResult> DefaultResult(IStorage storage, OperationId id, CancellationToken ct) =>
        throw new Unsupported(null, new NotSupportedException($"Storage connection {storage.GetType().Name} has no write result handler."));

    private sealed class HandlerWriteCallbacks(IStorageOwnerSource ownerSource, OperationScope scope, StorageWriteResult? writeResult) : IStorageWriteCallbacks
    {
        public Task<StorageMount> ResolveOwnerAsync(ItemId item, CancellationToken ct) => ownerSource.For(scope.Brain, scope.Origin)(item, ct);

        public Task<OperationResult> FormatResultAsync(IStorage storage, OperationId id, CancellationToken ct)
        {
            var handler = writeResult ?? (scope.Services.GetService(typeof(StorageWriteResult)) as StorageWriteResult) ?? Awaited(scope);
            return handler(storage, id, ct);
        }
    }
}
