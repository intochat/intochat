using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SignalContractAttribute(string contractId) : Attribute
{
    public SignalTypeId ContractId { get; } = new(contractId);
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EphemeralSignalAttribute : Attribute;

internal readonly record struct SignalTypeMetadata(SignalTypeId TypeId, bool IsEphemeral);

[JsonConverter(typeof(ParsableStringJsonConverter<SignalTypeId>))]
public readonly record struct SignalTypeId : IParsable<SignalTypeId>
{
    private static readonly ConcurrentDictionary<Type, SignalTypeMetadata> MemoizedMetadataByClrType = new();

    public SignalTypeId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("SignalTypeId must be 1-160 printable non-whitespace characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SignalTypeId Of<TSignal>() where TSignal : Signal => InspectClrType(typeof(TSignal)).TypeId;

    internal static SignalTypeMetadata InspectClrType(Type signalClrType)
    {
        ArgumentNullException.ThrowIfNull(signalClrType);
        if (!typeof(Signal).IsAssignableFrom(signalClrType))
        {
            throw new ArgumentException($"Type '{signalClrType.FullName}' must derive from Signal.", nameof(signalClrType));
        }

        return MemoizedMetadataByClrType.GetOrAdd(signalClrType, static clrType =>
        {
            var contractAttr = clrType.GetCustomAttribute<SignalContractAttribute>(inherit: false);
            var isEphemeral = clrType.IsDefined(typeof(EphemeralSignalAttribute), inherit: false);
            var typeId = contractAttr is not null
                ? contractAttr.ContractId
                : new SignalTypeId((clrType.FullName ?? clrType.Name).Replace('+', '.'));
            return new SignalTypeMetadata(typeId, isEphemeral);
        });
    }

    public static SignalTypeId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid SignalTypeId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out SignalTypeId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new SignalTypeId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 160
           && !value.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c));

    public override string ToString() => Value ?? string.Empty;
}

[JsonConverter(typeof(ParsableStringJsonConverter<SignalId>))]
public readonly record struct SignalId : IParsable<SignalId>
{
    public SignalId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("SignalId must be 1-128 printable characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SignalId NewUnique() => new($"sig:{Guid.NewGuid():N}");

    public static SignalId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid SignalId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out SignalId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new SignalId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}

[JsonConverter(typeof(ParsableStringJsonConverter<CausalTraceId>))]
public readonly record struct CausalTraceId : IParsable<CausalTraceId>
{
    public CausalTraceId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("CausalTraceId must be 1-128 printable characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static CausalTraceId NewUnique() => new($"trace:{Guid.NewGuid():N}");

    public static CausalTraceId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid CausalTraceId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out CausalTraceId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new CausalTraceId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}
