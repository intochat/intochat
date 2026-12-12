using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

/// <summary>What a form field holds and how the client draws it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FormFieldKind>))]
public enum FormFieldKind
{
    /// <summary>One line of text.</summary>
    Text,

    /// <summary>Several lines of text.</summary>
    Multiline,

    /// <summary>A secret. The client stores the typed value in the person's vault (<c>POST /secrets/{owner}</c>) and the submit carries
    /// only the returned reference in <c>SecretRefs</c>, because a submit is a journaled command and signal. A secret field's key inside
    /// <c>Values</c> is refused (control.secretInValues).</summary>
    Secret,

    /// <summary>A number (invariant culture); an empty value is allowed.</summary>
    Number,
}

/// <summary>A field of a form.</summary>
/// <param name="Key">The key its value is submitted under.</param>
/// <param name="Label">The text above the field.</param>
/// <param name="Kind">What it holds; a <see cref="FormFieldKind.Secret"/> field is submitted as a vault reference, never as a value.</param>
/// <param name="Value">Set when the parent owns the value (a controlled field): drawn until the person types, and a form with any such
/// field stores nothing on submit, it only signals Submitted. Null draws the form's last submitted value.</param>
/// <param name="Placeholder">The hint shown while empty.</param>
/// <param name="MaxLength">The longest value the parent accepts; a longer submit is refused (control.tooLong).</param>
/// <param name="IsReadOnly">True draws the value without editing; a submit naming it is refused (control.readOnlyField).</param>
public sealed record FormInput(
    string Key,
    string Label,
    FormFieldKind Kind = FormFieldKind.Text,
    string? Value = null,
    string? Placeholder = null,
    int? MaxLength = null,
    bool IsReadOnly = false);

/// <summary>A submitted value a form keeps, as it draws it.</summary>
/// <param name="Key">The field's key.</param>
/// <param name="Value">The last submitted value.</param>
public sealed record FormValue(string Key, string Value);

/// <summary>The refusal reasons of a submit routed to a form child.</summary>
public static class FormRefusals
{
    /// <summary>The alias of the submit command (<c>DigitalBrain.UI.Commands.Submit</c>, which this assembly cannot reference).</summary>
    public const string SubmitSignal = "control.submit";

    /// <summary>A submitted key names no field of the child's props.</summary>
    public const string UnknownField = "control.unknownField";

    /// <summary>A submitted key names a read-only field.</summary>
    public const string ReadOnlyField = "control.readOnlyField";

    /// <summary>A submitted value is longer than its field's MaxLength.</summary>
    public const string TooLong = "control.tooLong";

    /// <summary>A number field's value is not a number.</summary>
    public const string NotANumber = "control.notANumber";

    /// <summary>A secret field's key is inside the submit's values: a secret travels only as a vault reference in <c>secretRefs</c>.</summary>
    public const string SecretInValues = "control.secretInValues";

    /// <summary>A <c>secretRefs</c> key names a field that is not a secret.</summary>
    public const string NotASecretField = "control.notASecretField";

    /// <summary>A <c>secretRefs</c> value is not a vault reference (<c>secret://{owner}/{name}</c>).</summary>
    public const string NotASecretReference = "control.notASecretReference";

    /// <summary>The prefix of a vault reference (<c>DigitalBrain.Capabilities.Secrets.SecretReferences</c>, which this assembly cannot reference).</summary>
    public const string ReferencePrefix = "secret://";

    /// <summary>The submit carries no values object.</summary>
    public const string NoValues = "control.noValues";
}

/// <summary>The props of a form: what its parent decides. The client keeps typed text until Submit, which carries every editable value at once.</summary>
/// <param name="Fields">The fields, in order.</param>
/// <param name="SubmitLabel">The submit button's text.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the child key.</param>
/// <param name="OnSubmit">The parent's own command a submit is: the parent's Send runs it on the parent (".") in the same call, with the
/// submitted values added as <c>values</c>, and the child is not reached. Null routes the submit to the child, which signals Submitted.</param>
public sealed record FormProps(IReadOnlyList<FormInput> Fields, string SubmitLabel = "Submit", bool IsEnabled = true, string? AutomationName = null,
    Command? OnSubmit = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate, ICommandRedirect
{
    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSubmit is { } submit && signal == FormRefusals.SubmitSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Object
                ? CommandRedirects.With(submit, "values", values)
                : null;

    /// <inheritdoc />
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

    /// <inheritdoc />
    public bool Equals(FormProps? other) => other is not null && base.Equals(other) && SubmitLabel == other.SubmitLabel && Fields.SequenceEqual(other.Fields);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SubmitLabel, SequenceHash.Of(Fields));
}


/// <summary>The refusal reasons of a command routed to a slider child.</summary>
public static class SliderRefusals
{
    /// <summary>The alias of the set-value command (<c>DigitalBrain.UI.Commands.SetValue</c>, which this assembly cannot reference).</summary>
    public const string SetValueSignal = "control.setValue";

    /// <summary>A value that is no number or lies outside the child's props' range.</summary>
    public const string OutOfRange = "control.outOfRange";
}

/// <summary>The props of a slider: what its parent decides.</summary>
/// <param name="Label">The text above the slider.</param>
/// <param name="Min">The smallest value.</param>
/// <param name="Max">The largest value; a SetValue outside [Min, Max] is refused (control.outOfRange).</param>
/// <param name="Step">The distance between the values the client snaps to; 0 or less snaps to a hundredth of the range.</param>
/// <param name="Unit">Text drawn after the value, such as "%".</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label.</param>
/// <param name="Value">Set when the parent owns the value (a controlled slider): drawn instead of the slider's state, except while the
/// person drags, and a SetValue only signals ValueChanged; the slider stores nothing. Null leaves the value to the slider.</param>
public sealed record SliderProps(string Label, double Min = 0, double Max = 100, double Step = 1, string Unit = "", bool IsEnabled = true,
    string? AutomationName = null, double? Value = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
        => signal != SliderRefusals.SetValueSignal ? null
            : args is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("value", out var value) && value.TryGetDouble(out var number)
                && number >= Min && number <= Max ? null : SliderRefusals.OutOfRange;
}
