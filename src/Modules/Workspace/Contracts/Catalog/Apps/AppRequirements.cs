namespace IntoChat.OS.Modules.Apps;

public sealed record AppOperation(string Name, string Description);

public sealed record AppSetting(string Name, string Description, string Default);

public sealed record AppSlot(string Name, string Connector = "", string? Capability = null, bool Required = true)
{
    public string Binds => Capability ?? Connector;
}

public static class AppToolbarKinds
{
    public const string Button = "button";
    public const string Toggle = "toggle";
    public const string Slider = "slider";
    public const string Text = "text";
    public static readonly string[] All = [Button, Toggle, Slider, Text];
}

public sealed record AppToolbarEntry(
    string Operation,
    string Kind = AppToolbarKinds.Button,
    string? Icon = null,
    string? Label = null,
    double? Min = null,
    double? Max = null);

[Orleans.GenerateSerializer, Orleans.Alias("apps.requirements")]
public sealed record AppRequirements(
    [property: Orleans.Id(0)] string[]? SemanticTypes = null,
    [property: Orleans.Id(1)] string[]? Connectors = null,
    [property: Orleans.Id(2)] string[]? Secrets = null,
    [property: Orleans.Id(3)] string[]? Capabilities = null)
{
    public bool Equals(AppRequirements? other)
        => other is not null && Same(SemanticTypes, other.SemanticTypes) && Same(Connectors, other.Connectors)
            && Same(Secrets, other.Secrets) && Same(Capabilities, other.Capabilities);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        AddSorted(ref hash, SemanticTypes);
        AddSorted(ref hash, Connectors);
        AddSorted(ref hash, Secrets);
        AddSorted(ref hash, Capabilities);
        return hash.ToHashCode();
    }

    private static void AddSorted(ref HashCode hash, string[]? values)
    {
        if (values is null) { hash.Add(0); return; }
        var ordered = values.Order(StringComparer.Ordinal).ToArray();
        hash.Add(ordered.Length);
        foreach (var value in ordered) { hash.Add(value, StringComparer.Ordinal); }
    }

    private static bool Same(string[]? left, string[]? right) => (left ?? []).SequenceEqual(right ?? [], StringComparer.Ordinal);

    public AppRequirements Validated()
    {
        Check("semantic type", SemanticTypes);
        Check("connector", Connectors);
        Check("secret", Secrets);
        CheckCapabilities(Capabilities);
        return this;
    }

    private static void CheckCapabilities(string[]? ids)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var id in ids ?? [])
        {
            if (!DigitalBrain.Capabilities.CapabilityId.TryParse(id, out var parsed) || parsed.ToString() != id)
            {
                throw new InvalidDataException($"Required capability '{id}' is not a capability id: a lowercase name, '@', then a major version such as storage@1.");
            }
            if (!seen.Add(id)) { throw new InvalidDataException($"Required capability '{id}' is listed twice."); }
        }
    }

    private static void Check(string kind, string[]? ids)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var id in ids ?? [])
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 128 || !char.IsAsciiLetter(id[0])
                || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')))
            {
                throw new InvalidDataException($"Required {kind} '{id}' is not an id: a letter, then letters, digits, '.', '-' or '_'.");
            }
            if (!seen.Add(id)) { throw new InvalidDataException($"Required {kind} '{id}' is listed twice."); }
        }
    }
}
