using System.Collections.Frozen;
using DigitalBrain.UI;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

internal sealed record ModalSheetSpec(
    string Id,
    string Title,
    string Detail,
    FormInput[] Inputs,
    string SubmitLabel,
    string AutomationName,
    Func<Node[]>? ExtraActions = null)
{
    internal static readonly FrozenDictionary<string, ModalSheetSpec> All = BuildSpecs();

    internal static ModalSheetSpec Resolve(string sheet) => All.TryGetValue(sheet, out var spec)
        ? spec
        : new ModalSheetSpec(
            sheet,
            "Settings",
            $"Configure {sheet} settings.",
            [new FormInput("value", "Value", Placeholder: $"Enter value for {sheet}…", MaxLength: 256)],
            "Apply",
            $"Configure {sheet}");

    internal FormProps ToFormProps() => new(Inputs, SubmitLabel, AutomationName: AutomationName, OnSubmit: Sends(new SettingsSubmitSheet(Id)));

    private static FrozenDictionary<string, ModalSheetSpec> BuildSpecs() => new Dictionary<string, ModalSheetSpec>(StringComparer.Ordinal)
    {
        ["install-link"] = new(
            "install-link", "Install a Smart App",
            "Paste a verified Smart App link (https://intochat.app/a/...) to inspect its manifest and install.",
            [new FormInput("link", "Smart App link", Placeholder: "https://intochat.app/a/...", MaxLength: 512)],
            "Inspect & install", "Install Smart App from link"),
        ["ollama-config"] = new(
            "ollama-config", "Local model server",
            $"Configure local Ollama or LM Studio server endpoint ({IntoChatOSNames.LocalOllamaEndpoint}) and reasoning effort.",
            [
                new FormInput("endpoint", "Local server endpoint", Value: IntoChatOSNames.LocalOllamaEndpoint, Placeholder: IntoChatOSNames.LocalOllamaEndpoint, MaxLength: 256),
                new FormInput("reasoningEffort", "Reasoning effort", Value: "medium", Placeholder: "default, none, low, medium, high", MaxLength: 24),
            ],
            "Save endpoint", "Configure local model endpoint"),
        ["invite"] = new(
            "invite", "Invite a teammate",
            "Invite a teammate to this brain and assign Member or Guest permissions.",
            [
                new FormInput("handle", "Teammate @handle", Placeholder: "@teammate", MaxLength: 33),
                new FormInput("role", "Role (Member or Guest)", Value: "Member", Placeholder: "Member", MaxLength: 24),
            ],
            "Send invite", "Invite teammate"),
        ["export-archive"] = new(
            "export-archive", "Backup and restore",
            "Export a portable JSON archive of this brain's settings, profile, and deployed Synapse units, or restore from JSON.",
            [new FormInput("archiveJson", "Restore archive JSON (optional)", FormFieldKind.Multiline, Placeholder: "Paste portable brain archive JSON…", MaxLength: 262_144)],
            "Restore archive", "Restore brain archive",
            static () => [PrimaryButton("Export fresh archive", "download").Key("settings:sheet:export-now").Small().Sends(new SettingsExportBrain()).ToNode()]),
        ["confirm-delete"] = new(
            "confirm-delete", "Reset this brain",
            "Two-step confirmation required: type RESET to confirm resetting this brain and revoking active sessions.",
            [new FormInput("confirmation", "Type RESET to confirm", Placeholder: "RESET", MaxLength: 16)],
            "Confirm reset", "Confirm brain reset",
            static () => [DangerPrimaryButton("Reset brain now", Icons.Trash2).Key("settings:sheet:confirm-delete-cta").Small()
                .Sends(new SettingsSubmitSheet("confirm-delete", new Dictionary<string, string> { ["confirmation"] = "RESET" })).ToNode()]),
        ["conflict"] = new(
            "conflict", "File name conflicts",
            "Choose how Files resolves conflicting names during uploads and moves.",
            [new FormInput("policy", "Conflict policy (fail, rename, overwrite)", Value: "fail", Placeholder: "fail, rename, or overwrite", MaxLength: 24)],
            "Save conflict policy", "File conflict policy",
            static () =>
            [
                SoftButton("Fail on conflict", "shield-alert").Key("settings:sheet:conflict-fail").Small().Sends(new SettingsSetConflictPolicy("fail")).ToNode(),
                SoftButton("Keep both (rename)", "copy").Key("settings:sheet:conflict-rename").Small().Sends(new SettingsSetConflictPolicy("rename")).ToNode(),
                SoftButton("Replace existing", "refresh-cw").Key("settings:sheet:conflict-overwrite").Small().Sends(new SettingsSetConflictPolicy("overwrite")).ToNode(),
            ]),
    }.ToFrozenDictionary(StringComparer.Ordinal);
}
