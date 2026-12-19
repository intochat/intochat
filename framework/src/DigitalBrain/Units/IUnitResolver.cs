namespace DigitalBrain.Units;

public interface IUnitResolver
{
    Task<UnitHandle?> Resolve(BrainId brain, string alias, UnitView view, CancellationToken ct = default);
}
