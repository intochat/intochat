namespace DigitalBrain.Units;

public sealed class SynapseCatalogSource : ISynapseCatalogSource
{
    private readonly Lock _gate = new();
    private SynapseCatalog _current;
    private readonly Func<IUnitLoader?>? _units;

    public SynapseCatalogSource(SynapseCatalog initial)
        : this(initial, (Func<IUnitLoader?>?)null)
    {
    }

    public SynapseCatalogSource(SynapseCatalog initial, IUnitLoader? units)
        : this(initial, units is null ? null : () => units)
    {
    }

    public SynapseCatalogSource(SynapseCatalog initial, Func<IUnitLoader?>? units)
    {
        _current = initial ?? throw new ArgumentNullException(nameof(initial));
        _units = units;
    }

    public SynapseCatalog Static => Volatile.Read(ref _current);

    public SynapseCatalog Of(Type stateRecord)
    {
        ArgumentNullException.ThrowIfNull(stateRecord);
        return _units?.Invoke()?.CatalogOf(stateRecord) ?? Static;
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
