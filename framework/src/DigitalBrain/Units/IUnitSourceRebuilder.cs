namespace DigitalBrain.Units;

public interface IUnitSourceRebuilder
{
    Task<bool> Rebuild(BrainId brain, string sourceKey, CancellationToken ct = default);
}
