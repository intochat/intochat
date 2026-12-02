using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron("apps.studio")]
internal sealed class AppStudioNeuron : DigitalBrain.Neurons.Neuron, IAppStudio
{
    public Task<AppSnapshot> Author(string request, CancellationToken ct)
        => throw new NotSupportedException("Legacy app authoring has been removed.");

    public Task<AppSnapshot> Build(string request, CancellationToken ct)
        => throw new NotSupportedException("Legacy app building has been removed.");
}
