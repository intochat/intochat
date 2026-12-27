using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.companion-state")]
internal sealed record CompanionSettingsState(
    [property: Id(0)] bool OrbEnabled = true,
    [property: Id(1)] string MascotId = "ino",
    [property: Id(2)] string? Status = null)
{
    public CompanionSettingsState() : this(true, "ino", null) { }
}

[Signal("settings.companion.set-orb-enabled")]
public sealed record SetCompanionOrbEnabledSignal(bool Enabled) : Signal;

[Signal("settings.companion.pick-mascot")]
public sealed record PickCompanionMascotSignal(string MascotId) : Signal;

[GrainType("settings.companion")]
internal sealed class CompanionSettingsScreen(
    [PersistentState("settings-companion", "brain-state")] IPersistentState<CompanionSettingsState> state)
    : Screen<CompanionSettingsState>(state), ICompanionSettingsScreen
{
    private static readonly (string Id, string Name, string Tagline)[] Mascots =
    [
        ("ino", "Ino", "Orbital cognitive guide · calm & focused"),
        ("sizzy", "Sizzy", "Playful spark · energetic & expressive"),
        ("yasya", "Yasya", "Warm studio companion · gentle & creative"),
    ];

    protected override View Render(CompanionSettingsState s) => new("Desktop & Companion",
        Ui.VStack(
            Space.Lg,
            Ui.Heading("Desktop & Companion", 2, "Frameless 60fps Lottie living companion and global desktop shortcuts."),
            Ui.Panel(
                key: "panel:companion-toggle",
                title: "Floating Companion",
                child: Ui.SettingRow(
                    key: "row:orb-enabled",
                    title: "Show Floating Companion",
                    description: "Keep a transparent, frameless 60fps Lottie mascot floating on your desktop.",
                    control: Ui.Toggle("toggle:orb-enabled", "Enabled", s.OrbEnabled, new SetCompanionOrbEnabledSignal(!s.OrbEnabled)))),
            Ui.Panel(
                key: "panel:mascots",
                title: "Living Mascot (FigCraft + EffectCraft 60fps Lottie)",
                child: Ui.Grid(
                    3,
                    Space.Md,
                    [.. Mascots.Select(m => BuildMascotCard(m.Id, m.Name, m.Tagline, string.Equals(s.MascotId, m.Id, StringComparison.OrdinalIgnoreCase)))])),
            Ui.Panel(
                key: "panel:shortcuts",
                title: "Global Shortcuts",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow("row:hotkey-console", "Open IntoChat Console", Ui.Badge("Ctrl+Shift+Space", "neutral"), "Summon the floating command palette from any desktop app."),
                    Ui.SettingRow("row:hotkey-settings", "Open Settings", Ui.Badge("Ctrl+,", "neutral"), "Open IntoChat Settings in its dedicated native window."))),
            s.Status is { Length: > 0 } st ? Ui.StatusPill(StatusKind.Done, st) : null));

    private static Node BuildMascotCard(string id, string name, string tagline, bool selected)
        => Ui.Panel(
            key: $"panel:mascot-{id}",
            surface: selected ? SurfaceKind.Elevated : SurfaceKind.Recessed,
            padding: Space.Md,
            child: Ui.VStack(
                Space.Sm,
                Ui.Lottie($"lottie:mascot-{id}", $"assets/lottie/mascots/{id}/{id}_idle.json", width: 64, height: 64, semanticsLabel: $"{name} idle animation"),
                Ui.Heading(name, 3, tagline),
                Ui.Button(
                    $"btn:mascot-{id}",
                    selected ? "Active" : $"Use {name}",
                    new PickCompanionMascotSignal(id),
                    variant: selected ? ButtonVariant.Soft : ButtonVariant.Secondary,
                    small: true)));

    [On]
    public async Task On(SetCompanionOrbEnabledSignal msg)
    {
        await TryUpdateCompanionAsync(c => c.SetEnabled(msg.Enabled));
        await Show(State with { OrbEnabled = msg.Enabled, Status = msg.Enabled ? "Floating Companion enabled." : "Floating Companion hidden." });
    }

    [On]
    public async Task On(PickCompanionMascotSignal msg)
    {
        var id = string.IsNullOrWhiteSpace(msg.MascotId) ? "ino" : msg.MascotId.Trim().ToLowerInvariant();
        await TryUpdateCompanionAsync(c => c.SelectMascot(id));
        await Show(State with { MascotId = id, Status = $"Companion mascot switched to {id}." });
    }

    private async Task TryUpdateCompanionAsync(Func<ICompanion, Task> update)
    {
        if (!IsAttached) { return; }
        try
        {
            await update(ResolveContract<ICompanion>(new NeuronId(Id.Brain, "os.companion", ICompanion.DefaultKey)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }
}
