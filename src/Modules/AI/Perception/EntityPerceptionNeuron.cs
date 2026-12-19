using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.AI.Perception;

[Neuron("ai.perception"), StatelessNeuron]
internal sealed class EntityPerceptionNeuron(EntityPerceptionService? service = null)
    : Neuron, IEntityPerception
{
    private readonly EntityPerceptionService _service = service ?? new EntityPerceptionService();

    public Task<EntityPerceptionVector> InspectImageAsync(string imagePathOrUri, CancellationToken ct = default)
        => _service.InspectImageAsync(imagePathOrUri, ct);

    public Task<EntityPerceptionVector> InspectCodeTaskAsync(string workspacePath, string prompt, CancellationToken ct = default)
        => _service.InspectCodeTaskAsync(workspacePath, prompt, ct);
}
