using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.companion-state")]
internal sealed record CompanionSettingsState(
    [property: Id(0)] bool OrbEnabled = true,
    [property: Id(1)] string MascotId = "ino",
    [property: Id(2)] string? Status = null,
    [property: Id(3)] bool MinimizeToTray = true)
{
    public CompanionSettingsState() : this(true, "ino", null, true) { }
}

[Signal("settings.companion.set-orb-enabled")]
public sealed record SetCompanionOrbEnabledSignal(bool Enabled) : Signal;

[Signal("settings.companion.pick-mascot")]
public sealed record PickCompanionMascotSignal(string MascotId) : Signal;

[Signal("settings.companion.set-minimize-tray")]
public sealed record SetMinimizeToTraySignal(bool Enabled) : Signal;

[GrainType("settings.companion")]
internal sealed class CompanionSettingsScreen(
    [PersistentState("settings-companion", "brain-state")] IPersistentState<CompanionSettingsState> state)
    : Screen<CompanionSettingsState>(state), ICompanionSettingsScreen
{
    private static readonly (string Id, string Name, string Tagline)[] Mascots =
    [
        ("ino", "Ino", "Orbital guide · calm & focused"),
        ("sizzy", "Sizzy", "Playful spark · energetic"),
        ("yasya", "Yasya", "Warm studio companion"),
        ("ember", "Ember", "Solar kinetic · driven"),
        ("mochi", "Mochi", "Soft pastel · gentle"),
        ("nyx", "Nyx", "Midnight owl · analytical"),
        ("pip", "Pip", "Swift sprite · concise"),
        ("bramble", "Bramble", "Woodland sage · steady"),
        ("kumo", "Kumo", "Cloud drifter · serene"),
        ("vex", "Vex", "Tactical pulse · sharp"),
    ];

    protected override View Render(CompanionSettingsState s) => new("Desktop & Mascots",
        Layout.VStack(
            Space.Lg,
            new Heading("Desktop & Mascots", 2, "Command Center (Ctrl + /) and 10 Living 60fps Lottie Mascots."),
            new SettingSection(
                Key: "panel:companion-toggle",
                Eyebrow: "Desktop Shell",
                Children:
                [
                    new SettingRow(
                        Key: "row:orb-enabled",
                        Title: "Show Floating 60fps Lottie Companion",
                        Description: "Keeps your chosen living mascot docked on the desktop corner.",
                        Control: new Toggle("toggle:orb-enabled", "Enabled", s.OrbEnabled, Sends(new SetCompanionOrbEnabledSignal(!s.OrbEnabled)))),
                    new SettingRow(
                        Key: "row:hotkey-console",
                        Title: "Global Command Center Hotkey (Ctrl + /)",
                        Description: "Summons universal search and Ask Assistant from any window.",
                        Control: new KeyCap("Ctrl + /")),
                    new SettingRow(
                        Key: "row:minimize-tray",
                        Title: "Minimize to System Tray on Close",
                        Description: "Keeps notifications, calls, and mesh sync active in background.",
                        Control: new Toggle("toggle:minimize-tray", "Minimize to Tray", s.MinimizeToTray, Sends(new SetMinimizeToTraySignal(!s.MinimizeToTray)))),
                ]),
            Layout.Panel(
                key: "panel:mascots",
                title: "Living Mascots (10 FigCraft 60fps Lottie)",
                child: Layout.Grid(
                    2,
                    Space.Sm,
                    [.. Mascots.Select(m => BuildMascotCard(m.Id, m.Name, m.Tagline, string.Equals(s.MascotId, m.Id, StringComparison.OrdinalIgnoreCase)))])),
            s.Status is { Length: > 0 } st ? new StatusPill(StatusKind.Done, st) : null));

    private static Node BuildMascotCard(string id, string name, string tagline, bool selected)
        => Layout.Panel(
            key: $"panel:mascot-{id}",
            surface: selected ? SurfaceKind.Elevated : SurfaceKind.Recessed,
            padding: Space.Sm,
            child: Layout.HStack(
                Space.Sm,
                new Lottie($"lottie:mascot-{id}", $"assets/lottie/mascots/{id}/{id}_idle.json", Width: 44, Height: 44, SemanticsLabel: $"{name} idle animation"),
                Layout.VStack(
                    Space.Xs,
                    new Heading(name, 3, tagline),
                    new Button(
                        $"btn:mascot-{id}",
                        selected ? "Active" : $"Use {name}",
                        Variant: selected ? ButtonVariant.Soft : ButtonVariant.Secondary)
                        .Sends(new PickCompanionMascotSignal(id))
                        .WithSize(ControlSize.Sm))));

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

    [On]
    public Task On(SetMinimizeToTraySignal msg)
        => Show(State with { MinimizeToTray = msg.Enabled, Status = msg.Enabled ? "Minimize to system tray enabled." : "Close button exits immediately." });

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
