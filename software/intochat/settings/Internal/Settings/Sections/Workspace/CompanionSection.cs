using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

internal sealed class CompanionSection : ISettingsSection
{
    public const string SectionId = "companion";
    public const string FloatingOrbVariable = "companion.floating-orb";
    public const string MatchFlavorVariable = "companion.match-flavor";
    public const string StartAtLoginVariable = "companion.start-at-login";
    public const string RestoreWindowsVariable = "companion.restore-windows";
    public const string MascotPersonaVariable = "companion.persona";

    public IReadOnlyList<string> Pages => [SectionId];

    public Node Render(string pageId, SettingsContext context) => SettingsPageRenderer.Render(CompanionPage(context), context);

    private static SettingsPageModel CompanionPage(SettingsContext context)
    {
        var vars = context.App.Workspace.Variables ?? [];
        var floatingOrb = IsToggleEnabled(vars, FloatingOrbVariable, true);
        var matchFlavor = IsToggleEnabled(vars, MatchFlavorVariable, true);
        var startAtLogin = IsToggleEnabled(vars, StartAtLoginVariable, false);
        var restoreWindows = IsToggleEnabled(vars, RestoreWindowsVariable, false);
        var persona = FindValue(vars, MascotPersonaVariable)?.Trim() is { Length: > 0 } raw ? raw : "ino";

        SettingsGroupModel[] groups =
        [
            new("companion-persona", "Companion Mascot", [
                new("companion:persona", "Active mascot", "Choose the floating desktop companion persona shown on your desktop.",
                    Control: _ => new ActionRowNode([
                        PersonaButton("ino", "Ino", persona),
                        PersonaButton("sizzy", "Sizzy", persona),
                        PersonaButton("yasya", "Yasya", persona),
                        PersonaButton("vex", "Vex", persona),
                        PersonaButton("ember", "Ember", persona),
                        PersonaButton("mochi", "Mochi", persona),
                        PersonaButton("nyx", "Nyx", persona),
                        PersonaButton("pip", "Pip", persona),
                        PersonaButton("bramble", "Bramble", persona),
                        PersonaButton("kumo", "Kumo", persona),
                    ], MaxVisible: 10, AutomationName: "Companion mascot persona")),
                new("companion:floating-orb", "Floating Companion Orb", "Keep the floating companion orb available above desktop windows.", Control: _ => ToggleButton("companion:floating-orb-btn", FloatingOrbVariable, floatingOrb)),
                new("companion:match-flavor", "Match desktop theme flavor", "Adapt the companion orb palette to your active desktop theme.", Control: _ => ToggleButton("companion:match-flavor-btn", MatchFlavorVariable, matchFlavor)),
            ]),
            new("companion-tray", "System Tray & Startup", [
                new("companion:start-at-login", "Start at login", "Launch IntoChat in the system tray when you sign in to this computer.", Control: _ => ToggleButton("companion:start-at-login-btn", StartAtLoginVariable, startAtLogin)),
                new("companion:restore-windows", "Restore previous windows on startup", "Reopen your last workspace windows when IntoChat starts.", Control: _ => ToggleButton("companion:restore-windows-btn", RestoreWindowsVariable, restoreWindows)),
            ]),
            new("companion-hotkeys", "Global Hotkeys", [
                new("companion:global-console", "Global IntoChat Console", "Summon the floating console and Companion Mascot from any application.", Control: _ => HStack(Space.Xs, new KeyCap("Ctrl+/"), new KeyCap("⌘/"))),
                new("companion:all-shortcuts", "All keyboard shortcuts", "Inspect every in-app and global shortcut in Keyboard settings.", Control: _ => Kit.Button("Open Keyboard", new SettingsNavigate("keyboard"), ButtonVariant.Soft, "keyboard", "companion:open-keyboard", small: true)),
            ]),
        ];

        return new SettingsPageModel(SectionId, "Companion & Tray", "Floating companion orb, mascot persona, system tray startup, and global hotkeys.", groups);
    }

    private static string? FindValue(IReadOnlyList<UserVariableEntry> vars, string key)
        => vars.FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase))?.Value;

    private static bool IsToggleEnabled(IReadOnlyList<UserVariableEntry> vars, string key, bool defaultValue)
        => FindValue(vars, key) is { } raw && bool.TryParse(raw, out var parsed) ? parsed : defaultValue;

    private static Node PersonaButton(string id, string label, string current)
    {
        var selected = string.Equals(id, current, StringComparison.OrdinalIgnoreCase);
        return Kit.Button(label, new SettingsSetVariable(MascotPersonaVariable, id), selected ? ButtonVariant.Primary : ButtonVariant.Soft, key: $"companion:persona:{id}", small: true);
    }

    private static Node ToggleButton(string key, string variableKey, bool enabled)
        => Kit.Button(enabled ? "On" : "Off", new SettingsSetVariable(variableKey, enabled ? "false" : "true"), enabled ? ButtonVariant.Primary : ButtonVariant.Soft, key: key, small: true);
}
