using DigitalBrain;

namespace IntoChat.CreativeStudio.Screens;

[Signal("creative-studio.open")]
public sealed record CreativeStudioOpen(string? StudioId = null, string? Document = null, string? Mode = null, string? Input = null) : Signal;

[Signal("creative-studio.switch-studio")]
public sealed record CreativeStudioSwitchStudio(string? StudioId = null, string? Document = null, string? Id = null) : Signal;

[Signal("creative-studio.edit")]
public sealed record CreativeStudioEdit(string? Prompt = null, string? StudioId = null, string? Document = null, string? Mode = null) : Signal;

[Signal("creative-studio.run-command")]
public sealed record CreativeStudioRunCommand(string? CommandId = null, string? ParametersJson = null, string? StudioId = null, string? Document = null, string? Mode = null) : Signal;

[Signal("creative-studio.apply-preset")]
public sealed record CreativeStudioApplyPreset(string? Preset = null, string? StudioId = null, string? Document = null, string? Mode = null) : Signal;

[Signal("creative-studio.toggle-layer")]
public sealed record CreativeStudioToggleLayer(int? LayerIndex = null, string? LayerName = null) : Signal;

[Signal("creative-studio.switch-mode")]
public sealed record CreativeStudioSwitchMode(string? Mode = null) : Signal;

[Signal("creative-studio.ensure-bundle")]
public sealed record CreativeStudioEnsureBundle(string? StudioId = null) : Signal;

[Signal("creative-studio.search")]
public sealed record CreativeStudioSearch(string? Value = null) : Signal;
