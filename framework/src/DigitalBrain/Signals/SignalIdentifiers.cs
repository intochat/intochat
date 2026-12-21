using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SignalContractAttribute(string contractId) : Attribute
{
    public SignalTypeId ContractId { get; } = new(contractId);
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EphemeralSignalAttribute : Attribute;

[JsonConverter(typeof(SignalTypeIdJsonConverter))]
public readonly record struct SignalTypeId
{
    private static readonly ConcurrentDictionary<Type, SignalTypeId> MemoizedIdsByClrType = new();

    public SignalTypeId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("SignalTypeId must be 1-160 printable non-whitespace characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SignalTypeId Of<TSignal>() where TSignal : Signal => FromClrType(typeof(TSignal));

    public static SignalTypeId FromClrType(Type signalClrType)
    {
        ArgumentNullException.ThrowIfNull(signalClrType);
        if (!typeof(Signal).IsAssignableFrom(signalClrType))
        {
            throw new ArgumentException($"Type '{signalClrType.FullName}' must derive from Signal.", nameof(signalClrType));
        }

        return MemoizedIdsByClrType.GetOrAdd(signalClrType, static clrType =>
        {
            var attr = clrType.GetCustomAttribute<SignalContractAttribute>(inherit: false);
            return attr is not null
                ? attr.ContractId
                : new SignalTypeId((clrType.FullName ?? clrType.Name).Replace('+', '.'));
        });
    }

    public static bool TryParse([NotNullWhen(true)] string? text, out SignalTypeId id)
    {
        id = default;
        if (!IsValid(text)) { return false; }
        id = new SignalTypeId(text);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 160
           && !value.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c));

    public override string ToString() => Value ?? string.Empty;
}

public sealed class SignalTypeIdJsonConverter : JsonConverter<SignalTypeId>
{
    public override SignalTypeId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => SignalTypeId.TryParse(reader.GetString(), out var id)
            ? id
            : throw new JsonException("Invalid SignalTypeId JSON value.");

    public override void Write(Utf8JsonWriter writer, SignalTypeId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(SignalIdJsonConverter))]
public readonly record struct SignalId
{
    public SignalId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > 128 || value.Any(char.IsControl))
        {
            throw new ArgumentException("SignalId must be 1-128 printable characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SignalId Sequential(long sequence) => new($"sig:{sequence:D8}");

    public override string ToString() => Value ?? string.Empty;
}

public sealed class SignalIdJsonConverter : JsonConverter<SignalId>
{
    public override SignalId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("SignalId cannot be null."));

    public override void Write(Utf8JsonWriter writer, SignalId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(CausalTraceIdJsonConverter))]
public readonly record struct CausalTraceId
{
    public CausalTraceId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > 128 || value.Any(char.IsControl))
        {
            throw new ArgumentException("CausalTraceId must be 1-128 printable characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static CausalTraceId NewUnique() => new($"trace:{Guid.NewGuid():N}");

    public static CausalTraceId Parse(string text) => new(text);

    public override string ToString() => Value ?? string.Empty;
}

public sealed class CausalTraceIdJsonConverter : JsonConverter<CausalTraceId>
{
    public override CausalTraceId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("CausalTraceId cannot be null."));

    public override void Write(Utf8JsonWriter writer, CausalTraceId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

public readonly record struct OutcomeValence
{
    public static OutcomeValence Neutral { get; } = new(0f);
    public static OutcomeValence Positive { get; } = new(1f);
    public static OutcomeValence Negative { get; } = new(-1f);

    public OutcomeValence(float value)
    {
        if (float.IsNaN(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
        Value = Math.Clamp(value, -1f, 1f);
    }

    public float Value { get; }

    public bool IsNonZero => MathF.Abs(Value) > 1e-5f;
}
