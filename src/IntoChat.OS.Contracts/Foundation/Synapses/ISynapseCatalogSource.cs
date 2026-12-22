namespace DigitalBrain.Units;

public interface ISynapseCatalogSource
{
    SynapseCatalog Static { get; }

    SynapseCatalog Of(Type stateRecord);
}
