using System.Diagnostics.CodeAnalysis;

namespace IntoChat.Brains;

public static class NeuronAddress
{
    public static bool IsBrainId([NotNullWhen(true)] string? value)
        => BrainId.IsValid(value);

    public static string? ScopeOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (NeuronId.TryParse(key, out var neuronId))
        {
            return neuronId.Brain.Value;
        }

        var separator = key.IndexOf('/', StringComparison.Ordinal);
        return separator > 0 && BrainId.IsValid(key[..separator]) ? key[..separator] : null;
    }
}
