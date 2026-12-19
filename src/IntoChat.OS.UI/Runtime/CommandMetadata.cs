using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

[Signal(SignalAlias)]
public sealed record UiInert : Signal
{
    public const string SignalAlias = "ui.inert";
}

internal static class CommandMetadata
{
    public static Command Inert() => new(".", UiInert.SignalAlias);

    public static Command WithHint(Command command, string? guardReason, string? tooltip)
    {
        if (string.IsNullOrWhiteSpace(guardReason) && string.IsNullOrWhiteSpace(tooltip))
        {
            return command;
        }

        var map = ArgsOf(command);
        SetIfNotBlank(map, "guardReason", guardReason);
        SetIfNotBlank(map, "tooltip", tooltip);
        return command with { Args = RuntimeProtocol.SerializeToElement(map, typeof(Dictionary<string, JsonElement>)) };
    }

    public static Command? WithField(
        Command? command,
        bool hasExplicitLabel,
        string? explicitLabel,
        string? controlledValue,
        string? helper,
        string? error,
        bool liveChange,
        string? inlineSaveState = null,
        string? inlineSaveLabel = null)
    {
        var hasAnyMeta = hasExplicitLabel || controlledValue is not null || liveChange
            || !string.IsNullOrWhiteSpace(helper) || !string.IsNullOrWhiteSpace(error)
            || !string.IsNullOrWhiteSpace(inlineSaveState) || !string.IsNullOrWhiteSpace(inlineSaveLabel);
        if (!hasAnyMeta) { return command; }

        var baseCommand = command is null ? Inert()
            : string.IsNullOrEmpty(command.Target) ? command with { Target = "." } : command;
        var map = ArgsOf(baseCommand);
        ApplyFieldEntries(map, hasExplicitLabel, explicitLabel, controlledValue, helper, error, liveChange, inlineSaveState, inlineSaveLabel);
        return baseCommand with { Args = RuntimeProtocol.SerializeToElement(map, typeof(Dictionary<string, JsonElement>)) };
    }

    private static void ApplyFieldEntries(
        Dictionary<string, JsonElement> map,
        bool hasExplicitLabel,
        string? explicitLabel,
        string? controlledValue,
        string? helper,
        string? error,
        bool liveChange,
        string? inlineSaveState,
        string? inlineSaveLabel)
    {
        if (hasExplicitLabel) { map["uiLabel"] = RuntimeProtocol.SerializeToElement(explicitLabel ?? string.Empty, typeof(string)); }
        if (controlledValue is not null) { map["uiValue"] = RuntimeProtocol.SerializeToElement(controlledValue, typeof(string)); }
        SetIfNotBlank(map, "uiHelper", helper);
        SetIfNotBlank(map, "uiError", error);
        if (liveChange) { map["uiLive"] = RuntimeProtocol.SerializeToElement(true, typeof(bool)); }
        SetIfNotBlank(map, "uiInlineSave", inlineSaveState);
        SetIfNotBlank(map, "uiSaveLabel", inlineSaveLabel);
    }

    private static void SetIfNotBlank(Dictionary<string, JsonElement> map, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) { map[key] = RuntimeProtocol.SerializeToElement(value, typeof(string)); }
    }

    private static Dictionary<string, JsonElement> ArgsOf(Command command)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (command.Args is { ValueKind: JsonValueKind.Object } existing)
        {
            foreach (var prop in existing.EnumerateObject()) { map[prop.Name] = prop.Value.Clone(); }
        }
        return map;
    }
}
