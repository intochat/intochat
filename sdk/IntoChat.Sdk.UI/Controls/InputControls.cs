using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Controls;

public sealed record SearchBox : InputControl
{
    [JsonConstructor]
    public SearchBox(
        string Key,
        string? Value = null,
        string? Placeholder = null,
        string? ShortcutHint = null,
        bool LiveChange = false,
        Command? OnSubmit = null,
        Command? OnChange = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null)
        : base(Key)
    {
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.ShortcutHint = ShortcutHint;
        this.LiveChange = LiveChange;
        this.OnSubmit = OnSubmit;
        this.OnChange = OnChange;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShortcutHint { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }
}

public sealed record PasswordBox : InputControl
{
    [JsonConstructor]
    public PasswordBox(
        string Key,
        string Label,
        string? Value = null,
        string? Placeholder = null,
        bool Sealed = false,
        bool Revealable = true,
        string? Helper = null,
        string? Error = null,
        Command? OnSubmit = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.Sealed = Sealed;
        this.Revealable = Revealable;
        this.Helper = Helper;
        this.Error = Error;
        this.OnSubmit = OnSubmit;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Sealed { get; init; }

    public bool Revealable { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }
}

public sealed record PinInput : InputControl
{
    [JsonConstructor]
    public PinInput(
        string Key,
        int Length = 6,
        string? Value = null,
        string? Helper = null,
        string? Error = null,
        bool Masked = false,
        Command? OnSubmit = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Length = Length;
        this.Value = Value;
        this.Helper = Helper;
        this.Error = Error;
        this.Masked = Masked;
        this.OnSubmit = OnSubmit;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public int Length { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Masked { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }
}

public sealed record TextArea : InputControl
{
    [JsonConstructor]
    public TextArea(
        string Key,
        string Label,
        string? Value = null,
        string? Placeholder = null,
        int? MaxLength = null,
        int? MaxLines = null,
        string? Helper = null,
        string? Error = null,
        bool LiveChange = false,
        Command? OnSubmit = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.MaxLength = MaxLength;
        this.MaxLines = MaxLines;
        this.Helper = Helper;
        this.Error = Error;
        this.LiveChange = LiveChange;
        this.OnSubmit = OnSubmit;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLength { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLines { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }
}

public sealed record NumberBox : InputControl
{
    [JsonConstructor]
    public NumberBox(
        string Key,
        double Value,
        string? Label = null,
        double? Min = null,
        double? Max = null,
        double? Step = null,
        string? Unit = null,
        Command? OnChange = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null)
        : base(Key)
    {
        this.Value = Value;
        this.Label = Label;
        this.Min = Min;
        this.Max = Max;
        this.Step = Step;
        this.Unit = Unit;
        this.OnChange = OnChange;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
    }

    public double Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Min { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Max { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Step { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }
}

public sealed record TagInput : InputControl
{
    [JsonConstructor]
    public TagInput(
        string Key,
        IReadOnlyList<string> Tags,
        string? Label = null,
        string? Placeholder = null,
        Command? OnChange = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Tags = Tags;
        this.Label = Label;
        this.Placeholder = Placeholder;
        this.OnChange = OnChange;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public IReadOnlyList<string> Tags { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }

    public bool Equals(TagInput? other) =>
        other is not null
        && base.Equals(other)
        && Placeholder == other.Placeholder
        && Equals(OnChange, other.OnChange)
        && SequenceHash.Equal(Tags, other.Tags);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Placeholder, OnChange, SequenceHash.Of(Tags));
}

public sealed record FileDropZone : InputControl
{
    [JsonConstructor]
    public FileDropZone(
        string Key,
        string Prompt,
        string? AcceptHint = null,
        string? BrowseLabel = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Prompt = Prompt;
        this.AcceptHint = AcceptHint;
        this.BrowseLabel = BrowseLabel;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public string Prompt { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AcceptHint { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BrowseLabel { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }
}

public sealed record RadioGroup : InputControl
{
    [JsonConstructor]
    public RadioGroup(
        string Key,
        IReadOnlyList<ComboBoxOption> Options,
        string? Label = null,
        string? SelectedId = null,
        bool Horizontal = false,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Options = Options;
        this.Label = Label;
        this.SelectedId = SelectedId;
        this.Horizontal = Horizontal;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public IReadOnlyList<ComboBoxOption> Options { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Horizontal { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(RadioGroup? other) =>
        other is not null
        && base.Equals(other)
        && SelectedId == other.SelectedId
        && Horizontal == other.Horizontal
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Options, other.Options);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), SelectedId, Horizontal, OnSelect, SequenceHash.Of(Options));
}

public sealed record SegmentedControl : InputControl
{
    [JsonConstructor]
    public SegmentedControl(
        string Key,
        IReadOnlyList<ComboBoxOption> Options,
        string? SelectedId = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true,
        ControlSize? Size = null)
        : base(Key)
    {
        this.Options = Options;
        this.SelectedId = SelectedId;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Size = Size;
    }

    public IReadOnlyList<ComboBoxOption> Options { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(SegmentedControl? other) =>
        other is not null
        && base.Equals(other)
        && SelectedId == other.SelectedId
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Options, other.Options);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), SelectedId, OnSelect, SequenceHash.Of(Options));
}

public sealed record RangeSlider : InputControl
{
    [JsonConstructor]
    public RangeSlider(
        string Key,
        double Start,
        double End,
        double Min,
        double Max,
        string? Label = null,
        double? Step = null,
        string? Prefix = null,
        string? Unit = null,
        Command? OnChange = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Start = Start;
        this.End = End;
        this.Min = Min;
        this.Max = Max;
        this.Label = Label;
        this.Step = Step;
        this.Prefix = Prefix;
        this.Unit = Unit;
        this.OnChange = OnChange;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public double Start { get; init; }
    public double End { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Step { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Prefix { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }
}

public sealed record DatePicker : InputControl
{
    [JsonConstructor]
    public DatePicker(
        string Key,
        string? Label = null,
        string? ValueIso = null,
        IReadOnlyList<string>? Presets = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.ValueIso = ValueIso;
        this.Presets = Presets;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ValueIso { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Presets { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(DatePicker? other) =>
        other is not null
        && base.Equals(other)
        && ValueIso == other.ValueIso
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Presets, other.Presets);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), ValueIso, OnSelect, Presets is null ? 0 : SequenceHash.Of(Presets));
}

public sealed record TimePicker : InputControl
{
    [JsonConstructor]
    public TimePicker(
        string Key,
        string? Label = null,
        string? Value = null,
        IReadOnlyList<string>? Presets = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Presets = Presets;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Presets { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(TimePicker? other) =>
        other is not null
        && base.Equals(other)
        && Value == other.Value
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Presets, other.Presets);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Value, OnSelect, Presets is null ? 0 : SequenceHash.Of(Presets));
}

public sealed record ColorPicker : InputControl
{
    [JsonConstructor]
    public ColorPicker(
        string Key,
        string? Label = null,
        string? ValueHex = null,
        IReadOnlyList<string>? Swatches = null,
        int? OpacityPercent = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.ValueHex = ValueHex;
        this.Swatches = Swatches;
        this.OpacityPercent = OpacityPercent;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ValueHex { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Swatches { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OpacityPercent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(ColorPicker? other) =>
        other is not null
        && base.Equals(other)
        && ValueHex == other.ValueHex
        && OpacityPercent == other.OpacityPercent
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Swatches, other.Swatches);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), ValueHex, OpacityPercent, OnSelect, Swatches is null ? 0 : SequenceHash.Of(Swatches));
}

public sealed record ChatComposer : InputControl
{
    [JsonConstructor]
    public ChatComposer(
        string Key,
        string Mode,
        string? Value = null,
        string? Placeholder = null,
        string? ModelLabel = null,
        IReadOnlyList<string>? Attachments = null,
        string? VoiceStatus = null,
        Command? OnSubmit = null,
        Command? OnStop = null,
        Command? OnAttach = null,
        Command? OnSelectModel = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Mode = Mode;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.ModelLabel = ModelLabel;
        this.Attachments = Attachments;
        this.VoiceStatus = VoiceStatus;
        this.OnSubmit = OnSubmit;
        this.OnStop = OnStop;
        this.OnAttach = OnAttach;
        this.OnSelectModel = OnSelectModel;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public string Mode { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ModelLabel { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Attachments { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VoiceStatus { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnStop { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnAttach { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelectModel { get; init; }

    public bool Equals(ChatComposer? other) =>
        other is not null
        && base.Equals(other)
        && Mode == other.Mode
        && Value == other.Value
        && Placeholder == other.Placeholder
        && ModelLabel == other.ModelLabel
        && VoiceStatus == other.VoiceStatus
        && Equals(OnSubmit, other.OnSubmit)
        && Equals(OnStop, other.OnStop)
        && Equals(OnAttach, other.OnAttach)
        && Equals(OnSelectModel, other.OnSelectModel)
        && SequenceHash.Equal(Attachments, other.Attachments);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(base.GetHashCode());
        hash.Add(Mode);
        hash.Add(Value);
        hash.Add(Placeholder);
        hash.Add(ModelLabel);
        hash.Add(VoiceStatus);
        hash.Add(OnSubmit);
        hash.Add(OnStop);
        hash.Add(OnAttach);
        hash.Add(OnSelectModel);
        hash.Add(Attachments is null ? 0 : SequenceHash.Of(Attachments));
        return hash.ToHashCode();
    }
}
