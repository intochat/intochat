namespace DigitalBrain.Units;

public sealed class SynapseCatalogSource : ISynapseCatalogSource
{
    private readonly Lock _gate = new();
    private SynapseCatalog _current;

    public SynapseCatalogSource(SynapseCatalog initial)
    {
        _current = initial ?? throw new ArgumentNullException(nameof(initial));
    }

    public SynapseCatalog Static => Volatile.Read(ref _current);

    public SynapseCatalog Of(Type stateRecord)
    {
        ArgumentNullException.ThrowIfNull(stateRecord);
        return Static;
    }

    public void Merge(SynapseCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        lock (_gate) { _current = _current.Merge(catalog); }
    }

    public void Replace(string alias, SynapseCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(alias);
        ArgumentNullException.ThrowIfNull(catalog);
        lock (_gate) { _current = _current.Without(alias).Replace(catalog); }
    }

    public void Remove(string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);
        lock (_gate) { _current = _current.Without(alias); }
    }
}
