namespace DigitalBrain.Units;

public interface IUnitLoader
{
    UnitHandle? TryAcquire(BuildRef build);

    UnitHandle Acquire(BuildImage image);

    IReadOnlyList<BuildRef> Lingering();

    SynapseCatalog? CatalogOf(Type stateRecord);

    event Action<BuildRef, IReadOnlyList<Type>>? Loaded;

    event Action<BuildRef, IReadOnlyList<Type>>? Unloading;
}
