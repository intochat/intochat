using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Collections.Frozen;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Host.Configuration;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Rendering;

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

    internal Node BuildForm(string formKey, Func<string, FormInput[], string, string, Command?, bool, Node>? form)
        => form?.Invoke(formKey, Inputs, SubmitLabel, AutomationName, Sends(new SettingsSubmitSheet(Id)), true)
           ?? SettingsControls.RenderForm(formKey, Inputs, SubmitLabel, AutomationName, Sends(new SettingsSubmitSheet(Id)));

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
            static () => [Kit.Button("Export fresh archive", new SettingsExportBrain(), ButtonVariant.Primary, "download", "settings:sheet:export-now", small: true)]),
        ["confirm-delete"] = new(
            "confirm-delete", "Reset this brain",
            "Two-step confirmation required: type RESET to confirm resetting this brain and revoking active sessions.",
            [new FormInput("confirmation", "Type RESET to confirm", Placeholder: "RESET", MaxLength: 16)],
            "Confirm reset", "Confirm brain reset",
            static () => [Kit.Button("Reset brain now", new SettingsSubmitSheet("confirm-delete", new Dictionary<string, string> { ["confirmation"] = "RESET" }), ButtonVariant.DangerPrimary, Icons.Trash2, "settings:sheet:confirm-delete-cta", small: true)]),
        ["conflict"] = new(
            "conflict", "File name conflicts",
            "Choose how Files resolves conflicting names during uploads and moves.",
            [new FormInput("policy", "Conflict policy (fail, rename, overwrite)", Value: "fail", Placeholder: "fail, rename, or overwrite", MaxLength: 24)],
            "Save conflict policy", "File conflict policy",
            static () =>
            [
                Kit.Button("Fail on conflict", new SettingsSetConflictPolicy("fail"), ButtonVariant.Soft, "shield-alert", "settings:sheet:conflict-fail", small: true),
                Kit.Button("Keep both (rename)", new SettingsSetConflictPolicy("rename"), ButtonVariant.Soft, "copy", "settings:sheet:conflict-rename", small: true),
                Kit.Button("Replace existing", new SettingsSetConflictPolicy("overwrite"), ButtonVariant.Soft, "refresh-cw", "settings:sheet:conflict-overwrite", small: true),
            ]),
    }.ToFrozenDictionary(StringComparer.Ordinal);
}
