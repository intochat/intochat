using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SignalContractAttribute : Attribute
{
    public SignalContractAttribute(string contractId)
    {
        ContractId = new SignalTypeId(contractId);
    }

    public SignalTypeId ContractId { get; }
}

[JsonConverter(typeof(SignalTypeIdJsonConverter))]
public readonly record struct SignalTypeId
{
    private static readonly ConcurrentDictionary<Type, SignalTypeId> MemoizedSignalTypeIds = new();

    public SignalTypeId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("SignalTypeId must be 1-160 printable non-whitespace characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SignalTypeId FromSignalType<TSignal>() where TSignal : Signal => FromSignalType(typeof(TSignal));

    public static SignalTypeId FromSignalType(Type signalClrType)
    {
        ArgumentNullException.ThrowIfNull(signalClrType);
        if (!typeof(Signal).IsAssignableFrom(signalClrType))
        {
            throw new ArgumentException($"Type '{signalClrType.FullName}' does not derive from DigitalBrain.Signal.", nameof(signalClrType));
        }

        return MemoizedSignalTypeIds.GetOrAdd(signalClrType, static clrType =>
        {
            var attribute = clrType.GetCustomAttribute<SignalContractAttribute>(inherit: false);
            if (attribute is not null) { return attribute.ContractId; }
            var fullName = (clrType.FullName ?? clrType.Name).Replace('+', '.');
            return new SignalTypeId(fullName);
        });
    }

    public static SignalTypeId Parse(string text)
        => TryParse(text, out var id) ? id : throw new FormatException($"'{text}' is not a valid SignalTypeId.");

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
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return SignalTypeId.TryParse(text, out var id)
            ? id
            : throw new JsonException($"'{text}' is not a valid SignalTypeId.");
    }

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

    public static SignalId NewUnique() => new($"sig:{Guid.NewGuid():N}");

    public static SignalId Sequential(long counter) => new($"sig:{counter:D8}");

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
