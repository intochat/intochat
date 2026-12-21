using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DigitalBrain;

[JsonConverter(typeof(CapabilityIdJsonConverter))]
public readonly partial record struct CapabilityId
{
    public CapabilityId(string name, int majorVersion)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(majorVersion, 1);
        if (name is null || !NamePattern().IsMatch(name))
        {
            throw new ArgumentException("Capability name must start with a lowercase letter followed by up to 63 lowercase letters, digits, '.', or '-'.", nameof(name));
        }

        Name = name;
        MajorVersion = majorVersion;
    }

    public string Name { get; }

    public int MajorVersion { get; }

    public bool Satisfies(CapabilityId required)
        => string.Equals(Name, required.Name, StringComparison.Ordinal) && MajorVersion == required.MajorVersion;

    public static CapabilityId Parse(string text)
        => TryParse(text, out var id)
            ? id
            : throw new FormatException($"'{text}' is not a valid CapabilityId (expected 'name@major', e.g. 'solver.navier@1').");

    public static bool TryParse([NotNullWhen(true)] string? text, out CapabilityId id)
    {
        id = default;
        if (text is null) { return false; }
        var match = FullPattern().Match(text);
        if (!match.Success || !int.TryParse(match.Groups["major"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var major))
        {
            return false;
        }

        id = new CapabilityId(match.Groups["name"].Value, major);
        return true;
    }

    public override string ToString()
        => Name is null ? string.Empty : $"{Name}@{MajorVersion.ToString(CultureInfo.InvariantCulture)}";

    [GeneratedRegex("^(?<name>[a-z][a-z0-9.-]{0,63})@(?<major>[1-9][0-9]{0,8})$", RegexOptions.CultureInvariant)]
    private static partial Regex FullPattern();

    [GeneratedRegex("^[a-z][a-z0-9.-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}

public sealed class CapabilityIdJsonConverter : JsonConverter<CapabilityId>
{
    public override CapabilityId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return CapabilityId.TryParse(text, out var id)
            ? id
            : throw new JsonException($"'{text}' is not a valid CapabilityId.");
    }

    public override void Write(Utf8JsonWriter writer, CapabilityId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
