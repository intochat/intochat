using DigitalBrain.Access;
using DigitalBrain.Confirmation;

namespace DigitalBrain.Capabilities.Storage.Gating;

public enum StorageWritePolicy
{
    AlwaysConfirm = 0,

    WorkspaceDirect = 1,
}

public interface ISessionWriteTrustHook
{
    ValueTask<bool> IsSessionTrustedAsync(NeuronId storageNeuron, WritePlan plan, string conversationKey, CancellationToken ct = default);
}

public static class StorageWriteGate
{
    public static Task AuthorizeAsync(
        NeuronId storageNeuron, IStorage storage, WritePlan plan, Caller? caller,
        IStorageWriteAuthorizer? authorizer, IConfirmations? confirmations,
        StorageWritePolicy policy = StorageWritePolicy.AlwaysConfirm, CancellationToken ct = default)
        => AuthorizeAsync(storageNeuron, storage, plan, caller, authorizer, confirmations, sessionTrust: null, policy, ct);

    public static async Task AuthorizeAsync(
        NeuronId storageNeuron, IStorage storage, WritePlan plan, Caller? caller,
        IStorageWriteAuthorizer? authorizer, IConfirmations? confirmations,
        ISessionWriteTrustHook? sessionTrust,
        StorageWritePolicy policy = StorageWritePolicy.AlwaysConfirm, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(plan);
        if (policy == StorageWritePolicy.WorkspaceDirect && CanBypassWorkspaceConfirmation(storageNeuron.Brain, caller)) { return; }
        if (authorizer is not null && await authorizer.Consume(storageNeuron, plan, ct).ConfigureAwait(true)) { return; }
        if (plan.DryRun) { return; }
        if (await IsNonDestructiveSessionTrustedAsync(storageNeuron, plan, caller, sessionTrust, ct).ConfigureAwait(true)) { return; }
        if (confirmations is null) { throw new Denied(plan.Source ?? plan.TargetFolder); }
        var descriptor = await storage.Describe(ct).ConfigureAwait(true);
        var connection = new CapabilityConnection<IStorage>("storage", descriptor.Label, storage);
        var runner = new StorageWriteRunner((_, _) => Task.FromResult(connection), (_, _, _) => throw new InvalidOperationException("A confirmation does not execute writes."));
        var question = await runner.Confirmation(plan, ct).ConfigureAwait(true);
        var answer = await confirmations.Confirm(question, ct).ConfigureAwait(true);
        if (answer.Outcome != ConfirmationOutcome.Approved) { throw new Denied(plan.Source ?? plan.TargetFolder); }
    }

    private static ValueTask<bool> IsNonDestructiveSessionTrustedAsync(
        NeuronId storageNeuron, WritePlan plan, Caller? caller, ISessionWriteTrustHook? sessionTrust, CancellationToken ct)
    {
        if (sessionTrust is null || caller is null || caller.Brain != storageNeuron.Brain || string.IsNullOrWhiteSpace(caller.Conversation)
            || plan.RequiresPerson || plan.Kind == WriteKind.Delete || plan.Conflict == ConflictPolicy.Overwrite)
        {
            return ValueTask.FromResult(false);
        }

        return sessionTrust.IsSessionTrustedAsync(storageNeuron, plan, caller.Conversation, ct);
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
            _ => false,
        };
    }
}
