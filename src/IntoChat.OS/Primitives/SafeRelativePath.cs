using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Host.Primitives;

/// <summary>
/// Validated forward-slash relative path that cannot escape a storage or workspace root.
/// </summary>
[GenerateSerializer, Alias("os.safe-relative-path")]
public readonly record struct SafeRelativePath
{
    [Id(0)]
    public string Value { get; init; }

    private SafeRelativePath(string value) => Value = value;
    public static bool TryParse(string? raw, out SafeRelativePath path)
    {
        path = PathConfinement.TryNormalizeRelative(raw, out var normalized) ? new SafeRelativePath(normalized) : default;
        return normalized is not null;
    }

    public static SafeRelativePath Parse(string raw)
        => TryParse(raw, out var path)
            ? path
            : throw new ArgumentException($"Invalid or unsafe relative path '{raw}'.", nameof(raw));

    public string ResolveUnder(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        try
        {
            return PathConfinement.ResolveUnder(rootDirectory, Value, refuseLinks: false);
        }
        catch (ConfinementDenied denied)
        {
            throw new InvalidOperationException($"Resolved path '{Value}' escapes root directory.", denied);
        }
    }

    public override string ToString() => Value ?? string.Empty;
}
