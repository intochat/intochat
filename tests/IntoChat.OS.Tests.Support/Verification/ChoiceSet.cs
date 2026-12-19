using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace IntoChat.OS.UI;

public sealed class ChoiceSet
{
    private readonly Dictionary<string, IReadOnlyList<object?>> _byParameterName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Type, IReadOnlyList<object?>> _byType = [];

    public ChoiceSet ForParameter<T>(string parameterName, params T[] values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parameterName);
        ArgumentNullException.ThrowIfNull(values);
        _byParameterName[parameterName] = [.. values.Cast<object?>()];
        return this;
    }

    public ChoiceSet ForType<T>(params T[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _byType[typeof(T)] = [.. values.Cast<object?>()];
        return this;
    }

    public IReadOnlyList<object?> ValuesFor(ParameterInfo parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);

        if (parameter.GetCustomAttribute<SampleAttribute>() is { Values.Count: > 0 } sample)
        {
            return [.. sample.Values.Select(v => CoerceSample(v, parameter.ParameterType))];
        }

        if (parameter.Name is { Length: > 0 } name && _byParameterName.TryGetValue(name, out var byName) && byName.Count > 0)
        {
            return [.. byName.Select(v => CoerceSample(v, parameter.ParameterType))];
        }

        var underlying = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        if (_byType.TryGetValue(parameter.ParameterType, out var exactType) && exactType.Count > 0)
        {
            return exactType;
        }

        if (_byType.TryGetValue(underlying, out var underlyingValues) && underlyingValues.Count > 0)
        {
            return underlyingValues;
        }

        return DefaultValuesFor(parameter, underlying);
    }

    private static IReadOnlyList<object?> DefaultValuesFor(ParameterInfo parameter, Type underlying)
    {
        if (underlying == typeof(bool)) { return [false, true]; }
        if (underlying.IsEnum) { return [.. Enum.GetNames(underlying).Select(n => Enum.Parse(underlying, n))]; }
        if (underlying == typeof(string))
        {
            return parameter.HasDefaultValue && parameter.DefaultValue is string def && def.Length > 0
                ? [def, "alice"]
                : ["alice"];
        }
        if (underlying == typeof(int)) { return [1, 0]; }
        if (underlying == typeof(long)) { return [1L, 0L]; }
        if (underlying == typeof(decimal)) { return [50m, 30m]; }
        if (underlying == typeof(double)) { return [50d, 10d]; }
        if (parameter.HasDefaultValue) { return [parameter.DefaultValue]; }
        return [parameter.ParameterType.IsValueType ? GetZeroValue(parameter.ParameterType) : null];
    }

    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Value-type parameter fallback allocates a zero-initialized struct without invoking constructors.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Value-type parameter fallback allocates a zero-initialized struct without invoking constructors.")]
    private static object GetZeroValue(Type valueType)
        => RuntimeHelpers.GetUninitializedObject(valueType);

    private static object? CoerceSample(object? raw, Type targetType)
    {
        if (raw is null) { return null; }
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying.IsInstanceOfType(raw)) { return raw; }
        if (underlying == typeof(decimal)) { return Convert.ToDecimal(raw, CultureInfo.InvariantCulture); }
        if (underlying.IsEnum) { return raw is string s ? Enum.Parse(underlying, s, ignoreCase: true) : Enum.ToObject(underlying, raw); }
        return Convert.ChangeType(raw, underlying, CultureInfo.InvariantCulture);
    }
}
