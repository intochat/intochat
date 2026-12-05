using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Identity.Contracts.Handles;

namespace IntoChat.OS.Modules.Identity.Handles;

[Neuron(IHandleDirectory.TypeName)]
public sealed class HandleDirectoryNeuron : Neuron<HandleState>, IHandleDirectory
{
    private Task Save(HandleState next) => Store(next);

    public async Task<bool> Claim(string brainId)
    {
        RequireCallerOwnsBrain(brainId);
        if (string.IsNullOrEmpty(State.BrainId))
        {
            await Save(new HandleState { BrainId = brainId, ClaimedAt = Context.Time.GetUtcNow() });
            return true;
        }

        if (string.Equals(State.BrainId, brainId, StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    public async Task Release(string brainId)
    {
        RequireCallerOwnsBrain(brainId);
        if (string.Equals(State.BrainId, brainId, StringComparison.Ordinal))
        {
            await Save(new HandleState { BrainId = "" });
        }
    }

    private void RequireCallerOwnsBrain(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (Context.Caller is { } caller
            && caller.Actor is not DigitalBrain.Access.Actor.Kernel
            && !string.Equals(caller.Brain.Value, brainId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(
                $"Caller in brain '{caller.Brain.Value}' cannot claim or release a handle for brain '{brainId}'.");
        }
    }

    public Task<string?> Resolve()
    {
        return Task.FromResult<string?>(string.IsNullOrEmpty(State.BrainId) ? null : State.BrainId);
    }
}
