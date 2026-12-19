namespace DigitalBrain.Units;

public sealed class UnitHandle : IDisposable
{
    private Action<BuildRef>? _release;

    public BuildRef Build { get; }

    public SynapseCatalog Catalog { get; }

    public UnitHandle(BuildRef build, SynapseCatalog catalog, Action<BuildRef>? release)
    {
        Build = build;
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _release = release;
    }

    public static UnitHandle Static(SynapseCatalog catalog) =>
        new(new BuildRef("static", string.Empty), catalog, null);

    public Type StateOf(string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);
        return Catalog.States.TryGetValue(alias, out var state)
            ? state
            : throw new KeyNotFoundException($"Alias '{alias}' is not a state record of build '{Build.SourceKey}'.");
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _release, null)?.Invoke(Build);
    }
}
