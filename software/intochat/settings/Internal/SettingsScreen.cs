using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal;

[GenerateSerializer, Alias("settings.shell-state")]
internal sealed record SettingsShellState(
    [property: Id(0)] string ActivePane = "general")
{
    public SettingsShellState() : this("general") { }
}

[Signal("settings.select-pane")]
public sealed record SelectSettingsPane(string Pane) : Signal;

[Signal("settings.open")]
public sealed record SettingsOpen(string? Section = null, string? Input = null) : Signal;

[GrainType("app.settings")]
[OwnerSurface]
[Screen("app.settings", Title = "Settings", Icon = "sliders", Category = "System", Dock = 5)]
internal sealed class SettingsScreen(
    [PersistentState("settings-shell", "brain-state")] IPersistentState<SettingsShellState> state)
    : Screen<SettingsShellState>(state), ISettingsScreen
{
    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<SettingsScreen>(
        "settings",
        "2.2.0",
        description: "System settings for General profile, AI smart routing, Connections, and Appearance.",
        operations:
        [
            new("open", "Open Settings on the requested pane (general, ai, connections, or appearance)."),
            new("select-pane", "Switch the active Settings pane."),
        ]);

    protected override View Render(SettingsShellState s) => new("Settings",
        Ui.SplitPane(
            ratio: 0.24,
            leading: Ui.Panel(
                key: "panel:nav",
                title: "Settings",
                surface: SurfaceKind.Recessed,
                padding: Space.Sm,
                child: Ui.VStack(
                    Space.Xs,
                    NavButton("general", "General", Icons.Sliders, s.ActivePane),
                    NavButton("appearance", "Appearance & Themes", "palette", s.ActivePane),
                    NavButton("companion", "Desktop & Companion", Icons.Sparkles, s.ActivePane),
                    NavButton("ai", "AI & Vault Keys", "key", s.ActivePane),
                    NavButton("connections", "Connections & MCP", "plug", s.ActivePane))),
            trailing: s.ActivePane switch
            {
                "ai" => Child<IAiProvidersScreen>("ai"),
                "connections" => Child<IConnectionsScreen>("connections"),
                "appearance" => Child<IAppearanceScreen>("appearance"),
                "companion" => Child<ICompanionSettingsScreen>("companion"),
                _ => Child<IGeneralSettingsScreen>("general"),
            }));

    private static Button NavButton(string pane, string label, string icon, string active)
        => Ui.Button(
            key: $"btn:nav-{pane}",
            label: label,
            signal: new SelectSettingsPane(pane),
            variant: string.Equals(active, pane, StringComparison.Ordinal) ? ButtonVariant.Soft : ButtonVariant.Ghost,
            icon: icon);

    [On]
    public Task On(SelectSettingsPane msg)
        => Show(State with { ActivePane = NormalizePane(msg.Pane) });

    [On]
    public Task On(SettingsOpen msg)
        => Show(State with { ActivePane = NormalizePane(msg.Section ?? msg.Input) });

    private static string NormalizePane(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "ai" or "models" or "routing" or "providers" => "ai",
        "connections" or "connectors" or "mcp" or "vault" or "data" => "connections",
        "appearance" or "theme" or "style" => "appearance",
        "companion" or "desktop" or "mascot" or "orb" => "companion",
        _ => "general",
    };
}
