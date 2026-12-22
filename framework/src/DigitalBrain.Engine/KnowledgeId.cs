using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Engine;

public readonly record struct KnowledgeId : IParsable<KnowledgeId>
{
    public KnowledgeId(string value)
    {
        if (!IsValid(value)) { throw new ArgumentException("Invalid KnowledgeId.", nameof(value)); }
        Value = value;
    }

    public string Value { get; }

    public bool IsEmpty => string.IsNullOrEmpty(Value);

    public static bool IsValid([NotNullWhen(true)] string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 160) { return false; }
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i])) { return false; }
        }

        return true;
    }

    public static KnowledgeId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid KnowledgeId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out KnowledgeId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new KnowledgeId(s);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}
