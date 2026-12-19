namespace DigitalBrain.Neurons;

public interface IStateInspectable
{
    Task<System.Text.Json.JsonElement?> InspectState(CancellationToken cancellationToken = default);
}
