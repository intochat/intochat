namespace IntoChat.Sdk.UI.Signals;

[Signal("ui.control.clicked")]
public sealed record Clicked(string Key = "") : Signal;

[Signal("ui.control.toggled")]
public sealed record Toggled(string Key = "", bool Value = false) : Signal;

[Signal("ui.control.changed")]
public sealed record ValueChanged(string Key = "", string Value = "") : Signal;

[Signal("ui.control.submitted")]
public sealed record Submitted(string Key = "", string Value = "") : Signal;

[Signal("ui.control.selected")]
public sealed record Selected(string Key = "", string ItemId = "") : Signal;

[Signal("ui.control.hovered")]
public sealed record Hovered(string Key = "", bool IsHovered = false) : Signal;
