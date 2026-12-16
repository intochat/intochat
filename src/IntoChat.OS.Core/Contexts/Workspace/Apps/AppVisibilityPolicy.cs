using DigitalBrain.Access;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Apps;

// Which apps the launcher lists (apps.installed). Developer tools and the toy calculator are for people building the OS: a guest
// never sees them, nobody sees them unless the deployment turns Developer Mode on (on by default for a local install, off in the
// cloud), and in the cloud a tool backed by a dashboard is listed only when that dashboard is actually configured. Visibility is
// not authority: a hidden app is still governed by its own grants when something opens it directly.
internal sealed class AppVisibilityPolicy(IConfiguration? configuration = null)
{
    public const string DeveloperModeKey = "IntoChatOS:DeveloperMode";
    public const string DeveloperCategory = "Developer";

    // Developer tools whose screens may not declare the Developer category themselves, and toys that are not product apps.
    internal static readonly string[] DeveloperApps = ["creator", "orleans", "aspire", "devui", "gallery"];
    internal static readonly string[] ToyApps = [];

    // Apps folded into another app's surface: Usage lives in Settings > Billing & Usage, Vault lives in Settings > Vault & API keys,
    // and Friends lives in the native Chat workspace. The launcher never lists them.
    internal static readonly string[] FoldedApps = ["usage", "friends", "vault"];

    public bool Visible(string id, string? category, Caller? caller, string brain)
    {
        if (FoldedApps.Contains(id, StringComparer.OrdinalIgnoreCase)) { return false; }
        if (string.Equals(id, "installer", StringComparison.OrdinalIgnoreCase) && !IsInstallerVisible()) { return false; }
        if (!IsDeveloperApp(id, category)) { return true; }
        if (IsGuest(caller, brain) || !DeveloperMode) { return false; }
        return Cloud ? Backed(id) : LocalBacked(id);
    }

    public static bool IsDeveloperApp(string id, string? category)
        => string.Equals(category, DeveloperCategory, StringComparison.OrdinalIgnoreCase)
            || DeveloperApps.Contains(id, StringComparer.OrdinalIgnoreCase)
            || ToyApps.Contains(id, StringComparer.OrdinalIgnoreCase);

    private string? Topology => IntoChatOSNames.CanonicalTopology(configuration?[IntoChatOSNames.TopologyKey]);

    private bool Cloud => Topology == IntoChatOSNames.TopologyCloud;

    private bool DeveloperMode
        => (configuration is null ? null : Flag(DeveloperModeKey)) ?? !Cloud;

    // Bare-metal NVMe installer (`app.installer`) is hidden from normal desktop/web launchers unless running on
    // Linux live-ISO / bare-metal installer mode or explicitly enabled via INTOCHAT_ENABLE_INSTALLER=1 / config.
    private bool IsInstallerVisible()
    {
        if (Flag("IntoChatOS:Installer:Enabled") == true)
        {
            return true;
        }

        var enableFlag = ReadSetting("INTOCHAT_ENABLE_INSTALLER");
        if (string.Equals(enableFlag, "1", StringComparison.Ordinal)
            || string.Equals(enableFlag, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(ReadSetting("INTOCHAT_BOOT_MODE"), "installer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ReadSetting("INTOCHAT_INITIAL_APP"), "app.installer", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return OperatingSystem.IsLinux()
            && (Directory.Exists("/run/live/medium")
                || File.Exists("/run/live/medium")
                || Directory.Exists("/lib/live/mount")
                || File.Exists("/etc/intochat-live-iso"));
    }

    // Locally, dashboard tools remain visible unless explicitly disabled via configuration.
    private bool LocalBacked(string id) => id.ToLowerInvariant() switch
    {
        "orleans" => (Flag("OrleansDashboard:Enabled") ?? Flag("IntoChatOS:OrleansDashboard:Enabled")) != false,
        "devui" => Flag("IntoChatOS:DevUI:Enabled") != false
            || (Flag("OrleansDashboard:Enabled") ?? Flag("IntoChatOS:OrleansDashboard:Enabled")) != false,
        _ => true,
    };

    // A promoted Day-0 brain keeps its `try-*` brain ID while transferring ownership to a durable person principal
    // (`ext-*` / local account), so check the stamped caller's principal/actor first and only fall back to `brain` when no caller exists.
    private static bool IsGuest(Caller? caller, string brain)
        => caller is not null ? GuestSurface.Is(caller) : GuestSurface.IsGuestPrincipal(brain);

    // A dashboard-backed tool is listed in the cloud only when its dashboard is served there.
    private bool Backed(string id) => id.ToLowerInvariant() switch
    {
        "orleans" => (Flag("OrleansDashboard:Enabled") ?? Flag("IntoChatOS:OrleansDashboard:Enabled")) == true,
        "aspire" => !string.IsNullOrWhiteSpace(configuration?["IntoChatOS:AspireDashboardUrl"]),
        "devui" => Flag("IntoChatOS:DevUI:Enabled") == true,
        _ => true,
    };

    private string? ReadSetting(string key)
        => configuration?[key] ?? Environment.GetEnvironmentVariable(key);

    private bool? Flag(string key)
        => bool.TryParse(configuration?[key], out var value) ? value : null;
}
