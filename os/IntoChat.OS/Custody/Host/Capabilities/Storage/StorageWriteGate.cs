using IntoChat.Access;
using IntoChat.Confirmation;
using IntoChat.Operations;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.Tools.Confirmation;

namespace IntoChat.Capabilities.Storage.Gating;

public enum StorageWritePolicy
{
    AlwaysConfirm = 0,

    WorkspaceDirect = 1,
}

public static class StorageWriteGate
{
    public static async Task AuthorizeAsync(
        NeuronId storageNeuron, IStorage storage, WritePlan plan, Caller? caller,
        IStorageWriteAuthorizer? authorizer, IBrain? brain, IConfirmations? confirmations,
        StorageWritePolicy policy = StorageWritePolicy.AlwaysConfirm, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(plan);
        if (policy == StorageWritePolicy.WorkspaceDirect && CanBypassWorkspaceConfirmation(storageNeuron.Brain, caller)) { return; }
        if (authorizer is not null && await authorizer.Consume(storageNeuron, plan, ct).ConfigureAwait(true)) { return; }
        if (plan.DryRun) { return; }
        if (brain is null || confirmations is null) { throw new Denied(plan.Source ?? plan.TargetFolder); }
        var descriptor = await storage.Describe(ct).ConfigureAwait(true);
        var connection = new StorageMount("storage", descriptor.Label, storage);
        var runner = new StorageWriteRunner(new ConfirmationOnlyCallbacks(connection));
        var question = await runner.Confirmation(plan, ct).ConfigureAwait(true);
        var answer = await ConfirmationAwaiter.ConfirmAsync(brain, confirmations, question, ct).ConfigureAwait(true);
        if (!answer.Approved) { throw new Denied(plan.Source ?? plan.TargetFolder); }
    }

    internal static bool CanBypassWorkspaceConfirmation(BrainId neuronBrain, Caller? caller)
    {
        if (caller is null || caller.Brain != neuronBrain)
        {
            return false;
        }

        return caller.Actor switch
        {
            Actor.Person => caller.IsPersonInPerson(neuronBrain),
            Actor.Module or Actor.Kernel => true,
            Actor.Agent => !caller.RemoteVerified && caller.For is { Principal.Length: > 0 } p && !AppPrincipal.IsApp(p.Principal),
            _ => false,
        };
    }

    private sealed class ConfirmationOnlyCallbacks(StorageMount connection) : IStorageWriteCallbacks
    {
        public Task<StorageMount> ResolveOwnerAsync(ItemId item, CancellationToken ct) => Task.FromResult(connection);
        public Task<OperationResult> FormatResultAsync(IStorage storage, OperationId id, CancellationToken ct)
            => throw new InvalidOperationException("A confirmation does not execute writes.");
    }
}
