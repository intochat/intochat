using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.SoftwareEngineering.Contracts;

namespace IntoChat.OS.Modules.Workspace.DevBox;

/// <summary>
/// Keyed parallel worker lane grain (<c>[Neuron("swe.worker-lane")]</c>, keyed <c>lane-1..lane-20</c>)
/// delegating isolated worktree execution to <see cref="SweGuildService"/>.
/// </summary>
[Neuron("swe.worker-lane")]
internal sealed class SweWorkerLaneNeuron(SweGuildService guildService) : Neuron, ISweWorkerLane
{
    public Task<SweWorkerLaneOutcome> ExecuteSlice(SweWorkerLaneRequest request, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        if (caller.Actor is not (Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent))
        {
            throw new UnauthorizedAccessException($"SweWorkerLane refuses untrusted caller '{caller.Actor.GetType().Name}'.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return guildService.ExecuteSingleLaneCoreAsync(Id.Brain, Context.Caller, request, ct);
    }
}
