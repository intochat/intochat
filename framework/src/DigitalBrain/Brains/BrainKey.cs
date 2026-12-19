namespace DigitalBrain.Brains;

public static class BrainKey
{
    public static string BrainOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Identity.CompoundGrainKey.TryParse(key, out var compound))
        {
            return compound.Brain.Value;
        }
        var separator = key.IndexOf('/', StringComparison.Ordinal);
        return separator < 0 ? key : key[..separator];
    }

    public static bool BelongsTo(string key, string brain)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrEmpty(brain);
        return key.Length == brain.Length
            ? string.Equals(key, brain, StringComparison.Ordinal)
            : key.Length > brain.Length && key[brain.Length] == '/' && key.StartsWith(brain, StringComparison.Ordinal);
    }

    public static string? ScopeOf(string key) => NeuronAddress.ScopeOf(key);
}
