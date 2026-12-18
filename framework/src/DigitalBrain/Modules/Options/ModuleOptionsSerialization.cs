using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Validation;
using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Modules.Options;

public static class ModuleOptionsSerialization
{
    public const string OptionsKeySuffix = ":Options";

    // Options are ordinary configuration: every property flattens to a key under
    // {Root}:Modules:{Name}:Options, so a host's own configuration (env, args, files)
    // overrides a code-declared default by standard precedence — no side channel.
    public static Dictionary<string, string?> FlattenOptions<TOptions>(TOptions options, string moduleName)
        where TOptions : class
        => ModuleConfiguration.Flatten(options!, OptionsKey(moduleName));

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "JIT fallback only; Native AOT binds module options via BindSectionAot over AotPreservationGenerator-rooted option types.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JIT fallback only; Native AOT binds module options via BindSectionAot without dynamic code generation.")]
    public static TOptions GetModuleOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TOptions>(this IConfiguration configuration, string moduleName)
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(OptionsKey(moduleName));
        var options = !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported
            ? BindSectionAot<TOptions>(section)
            : (TOptions?)DynamicGet(section, typeof(TOptions)) ?? new TOptions();
        Validate(options, moduleName);
        return options;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "JIT fallback only; Native AOT binds module options via BindSectionAot over AotPreservationGenerator-rooted option types.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JIT fallback only; Native AOT binds module options via BindSectionAot without dynamic code generation.")]
    private static object? DynamicGet(IConfigurationSection section, Type type)
    {
        Func<IConfiguration, Type, object?> bind = Microsoft.Extensions.Configuration.ConfigurationBinder.Get;
        return bind(section, type);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Module option types and nested record properties are preserved at compile time by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Module option types and nested record properties are preserved at compile time by AotPreservationGenerator.")]
    private static TOptions BindSectionAot<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TOptions>(IConfigurationSection section)
        where TOptions : class, new()
    {
        if (!section.Exists())
        {
            return new TOptions();
        }

        var buffer = new System.Buffers.ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteSectionJson(writer, section, typeof(TOptions));
        }

        return (TOptions?)RuntimeProtocol.Deserialize(buffer.WrittenSpan, typeof(TOptions)) ?? new TOptions();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Module option types and nested properties are preserved at compile time by AotPreservationGenerator.")]
    private static void WriteSectionJson(Utf8JsonWriter writer, IConfigurationSection section, Type? targetType)
    {
        var type = targetType is null ? null : (Nullable.GetUnderlyingType(targetType) ?? targetType);
        var children = section.GetChildren().ToArray();

        if (children.Length == 0)
        {
            WriteScalarJson(writer, section.Value, type);
            return;
        }

        var isIndexedArray = children.All(static c => int.TryParse(c.Key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _))
            && (type is null || (type != typeof(string) && (type.IsArray || (type.IsGenericType && !typeof(System.Collections.IDictionary).IsAssignableFrom(type)
                && type.GetInterfaces().Any(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                && !type.GetInterfaces().Any(static i => i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(IDictionary<,>) || i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)))))));

        if (isIndexedArray)
        {
            var elementType = type?.IsArray == true
                ? type.GetElementType()
                : type?.GetInterfaces().FirstOrDefault(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
            writer.WriteStartArray();
            foreach (var child in children.OrderBy(static c => int.Parse(c.Key, System.Globalization.CultureInfo.InvariantCulture)))
            {
                WriteSectionJson(writer, child, elementType);
            }

            writer.WriteEndArray();
            return;
        }

        Type? dictValType = null;
        if (type is not null)
        {
            var dictFace = new[] { type }.Concat(type.GetInterfaces()).FirstOrDefault(static i =>
                i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(IDictionary<,>) || i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));
            if (dictFace is not null)
            {
                dictValType = dictFace.GetGenericArguments()[1];
            }
        }

        var props = dictValType is null && type is not null
            ? type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            : [];

        writer.WriteStartObject();
        foreach (var child in children)
        {
            var prop = props.FirstOrDefault(p => string.Equals(p.Name, child.Key, StringComparison.OrdinalIgnoreCase));
            var jsonKey = prop is not null ? (prop.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>()?.Name ?? prop.Name) : child.Key;
            writer.WritePropertyName(jsonKey);
            WriteSectionJson(writer, child, dictValType ?? prop?.PropertyType);
        }

        writer.WriteEndObject();
    }

    private static void WriteScalarJson(Utf8JsonWriter writer, string? raw, Type? type)
    {
        if (raw is null)
        {
            writer.WriteNullValue();
            return;
        }

        if (type == typeof(bool) && bool.TryParse(raw, out var b))
        {
            writer.WriteBooleanValue(b);
            return;
        }

        if ((type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte))
            && long.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var l))
        {
            writer.WriteNumberValue(l);
            return;
        }

        if ((type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort))
            && ulong.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var ul))
        {
            writer.WriteNumberValue(ul);
            return;
        }

        if ((type == typeof(double) || type == typeof(float) || type == typeof(decimal))
            && decimal.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dec))
        {
            writer.WriteNumberValue(dec);
            return;
        }

        writer.WriteStringValue(raw);
    }

    public static void Validate<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TOptions>(TOptions options, string moduleName) where TOptions : class, IModuleOptions
    {
        ValidateRequired(options, moduleName);
        try { options.Validate(); }
        catch (ModuleValidationException failure)
        {
            var prefix = OptionsKey(moduleName);
            throw new ModuleValidationException([.. failure.Issues.Select(issue => issue with
            {
                Path = issue.Path.Length == 0 ? prefix
                    : issue.Path.Equals(prefix, StringComparison.Ordinal) || issue.Path.StartsWith(prefix + ":", StringComparison.Ordinal)
                        ? issue.Path : prefix + ":" + issue.Path,
            })]);
        }
    }

    // Eager, at bind time: a [Setting(Required = true)] member that is null, default or blank fails
    // before Validate(). The message names the configuration key, never a value.
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Value-type option properties always have default value constructors.")]
    public static void ValidateRequired<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TOptions>(TOptions options, string moduleName) where TOptions : class
    {
        ArgumentNullException.ThrowIfNull(options);
        List<ValidationIssue> issues = [];
        foreach (var property in typeof(TOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetCustomAttribute<SettingAttribute>() is not { Required: true }) { continue; }
            var value = property.GetValue(options);
            var missing = value is null
                || value is string text && string.IsNullOrWhiteSpace(text)
                || property.PropertyType.IsValueType && value.Equals(Activator.CreateInstance(property.PropertyType));
            if (missing)
            {
                issues.Add(new($"{OptionsKey(moduleName)}:{property.Name}", "required", "A value is required."));
            }
        }
        if (issues.Count != 0) { throw new ModuleValidationException([.. issues]); }
    }

    public static string OptionsKey(string moduleName) => ModuleConfiguration.ModuleOptionsSection(moduleName);
}
