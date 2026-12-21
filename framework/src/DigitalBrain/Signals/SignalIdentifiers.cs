using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SignalContractAttribute(string contractId) : Attribute
{
    public SignalTypeId ContractId { get; } = new(contractId);
}

[JsonConverter(typeof(ParsableStringJsonConverter<SignalTypeId>))]
public readonly record struct SignalTypeId : IParsable<SignalTypeId>
{
    private static readonly ConcurrentDictionary<Type, SignalTypeId> RegisteredByClrType = new();

    public SignalTypeId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("SignalTypeId must be 1-160 printable non-whitespace characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SignalTypeId Of<TSignal>() where TSignal : Signal => ForType(typeof(TSignal));

    public static SignalTypeId Of(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return ForType(signal.GetType());
    }

    public static void Register<TSignal>(SignalTypeId typeId) where TSignal : Signal
        => RegisteredByClrType[typeof(TSignal)] = typeId;

    internal static SignalTypeId ForType(Type clrType)
    {
        ArgumentNullException.ThrowIfNull(clrType);
        return RegisteredByClrType.GetOrAdd(
            clrType,
            static t => new SignalTypeId((t.FullName ?? t.Name).Replace('+', '.')));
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

    public static bool IsValid([NotNullWhen(true)] string? value) => IdGuard.IsNoWhitespace(value, 160);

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

    public static bool IsValid([NotNullWhen(true)] string? value) => IdGuard.IsPrintable(value, 128);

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

    public static bool IsValid([NotNullWhen(true)] string? value) => IdGuard.IsPrintable(value, 128);

    public override string ToString() => Value ?? string.Empty;
}
