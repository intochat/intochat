using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

[JsonConverter(typeof(JsonStringEnumConverter<FormFieldKind>))]
public enum FormFieldKind
{
    Text,

    Multiline,

    Secret,

    Number,
}

public sealed record FormInput(
    string Key,
    string Label,
    FormFieldKind Kind = FormFieldKind.Text,
    string? Value = null,
    string? Placeholder = null,
    int? MaxLength = null,
    bool IsReadOnly = false);

public sealed record FormValue(string Key, string Value);

public static class FormRefusals
{
    public const string SubmitSignal = "control.submit";

    public const string UnknownField = "control.unknownField";

    public const string ReadOnlyField = "control.readOnlyField";

    public const string TooLong = "control.tooLong";

    public const string NotANumber = "control.notANumber";

    public const string SecretInValues = "control.secretInValues";

    public const string NotASecretField = "control.notASecretField";

    public const string NotASecretReference = "control.notASecretReference";

    public const string ReferencePrefix = "secret://";

    public const string NoValues = "control.noValues";
}

public sealed record FormProps(IReadOnlyList<FormInput> Fields, string SubmitLabel = "Submit", bool IsEnabled = true, string? AutomationName = null,
    Command? OnSubmit = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate, ICommandRedirect
{
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSubmit is { } submit && signal == FormRefusals.SubmitSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Object
                ? CommandRedirects.With(submit, "values", values)
                : null;

    public string? RefusalOf(string signal, JsonElement? args)
    {
        if (signal != FormRefusals.SubmitSignal) { return null; }
        if (args is not { ValueKind: JsonValueKind.Object } json || !json.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Object)
        {
            return FormRefusals.NoValues;
        }
        foreach (var entry in values.EnumerateObject())
        {
            if (Fields.FirstOrDefault(field => field.Key == entry.Name) is not { } field) { return FormRefusals.UnknownField; }
            if (field.Kind == FormFieldKind.Secret) { return FormRefusals.SecretInValues; }
            if (field.IsReadOnly) { return FormRefusals.ReadOnlyField; }
            var value = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() ?? "" : entry.Value.GetRawText();
            if (field.MaxLength is { } max && value.Length > max) { return FormRefusals.TooLong; }
            if (field.Kind == FormFieldKind.Number && value.Length > 0
                && !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
            {
                return FormRefusals.NotANumber;
            }
        }
        return SecretRefsRefusal(json);
    }

    private string? SecretRefsRefusal(JsonElement args)
    {
        if (!args.TryGetProperty("secretRefs", out var refs) || refs.ValueKind == JsonValueKind.Null) { return null; }
        if (refs.ValueKind != JsonValueKind.Object) { return FormRefusals.NotASecretReference; }
        foreach (var entry in refs.EnumerateObject())
        {
            if (Fields.FirstOrDefault(field => field.Key == entry.Name) is not { } field) { return FormRefusals.UnknownField; }
            if (field.Kind != FormFieldKind.Secret) { return FormRefusals.NotASecretField; }
            if (field.IsReadOnly) { return FormRefusals.ReadOnlyField; }
            if (entry.Value.ValueKind != JsonValueKind.String || entry.Value.GetString() is not { } reference
                || !reference.StartsWith(FormRefusals.ReferencePrefix, StringComparison.Ordinal) || reference.Length <= FormRefusals.ReferencePrefix.Length)
            {
                return FormRefusals.NotASecretReference;
            }
        }
        return null;
    }

    public bool Equals(FormProps? other) => other is not null && base.Equals(other) && SubmitLabel == other.SubmitLabel && Fields.SequenceEqual(other.Fields);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SubmitLabel, SequenceHash.Of(Fields));
}


public static class SliderRefusals
{
    public const string SetValueSignal = "control.setValue";

    public const string OutOfRange = "control.outOfRange";
}

public sealed record SliderProps(string Label, double Min = 0, double Max = 100, double Step = 1, string Unit = "", bool IsEnabled = true,
    string? AutomationName = null, double? Value = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    public string? RefusalOf(string signal, JsonElement? args)
        => signal != SliderRefusals.SetValueSignal ? null
            : args is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("value", out var value) && value.TryGetDouble(out var number)
                && number >= Min && number <= Max ? null : SliderRefusals.OutOfRange;
}
