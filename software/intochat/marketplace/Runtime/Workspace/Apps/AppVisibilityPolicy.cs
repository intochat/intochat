using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.Sandbox.Apps;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal sealed class AppVisibilityPolicy(IConfiguration? configuration = null) : IAppVisibility
{
    public const string DeveloperModeKey = "IntoChatOS:DeveloperMode";
    public const string DeveloperCategory = "Developer";

    internal static readonly string[] DeveloperApps = ["creator", "orleans", "aspire", "devui"];

    // "friends" was a shipped app, so a brain may still hold its stored copy and nothing else keeps that off the list.
    // "vault" needs no entry: it is a retired name, and no list shows a retired name.
    internal static readonly string[] FoldedApps = ["usage", "friends"];

    public bool Visible(string id, string? category, Caller? caller, string brain)
    {
        if (string.IsNullOrWhiteSpace(id) || FoldedApps.Contains(id, StringComparer.OrdinalIgnoreCase)) { return false; }
        if ((string.Equals(id, "installer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "os-installer", StringComparison.OrdinalIgnoreCase))
            && !IsInstallerVisible())
        {
            return false;
        }
        if (!IsDeveloperApp(id, category)) { return true; }
        if (IsGuest(caller, brain) || !DeveloperMode) { return false; }
        return Cloud ? Backed(id) : LocalBacked(id);
    }

    public static bool IsDeveloperApp(string id, string? category)
        => string.Equals(category, DeveloperCategory, StringComparison.OrdinalIgnoreCase)
            || DeveloperApps.Contains(id, StringComparer.OrdinalIgnoreCase);

    private string? Topology => IntoChatOSNames.CanonicalTopology(configuration?[IntoChatOSNames.TopologyKey]);

    private bool Cloud => Topology == IntoChatOSNames.TopologyCloud;

    private bool DeveloperMode => (configuration is null ? null : Flag(DeveloperModeKey)) ?? !Cloud;

    private bool IsInstallerVisible()
    {
        if (Flag("IntoChatOS:Installer:Enabled") == true || Flag("IntoChatOS:LiveIso") == true) { return true; }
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

    private bool LocalBacked(string id) => id.ToLowerInvariant() switch
    {
        "orleans" => (Flag("OrleansDashboard:Enabled") ?? Flag("IntoChatOS:OrleansDashboard:Enabled")) != false,
        "devui" => Flag("IntoChatOS:DevUI:Enabled") != false
            || (Flag("OrleansDashboard:Enabled") ?? Flag("IntoChatOS:OrleansDashboard:Enabled")) != false,
        _ => true,
    };

    private static bool IsGuest(Caller? caller, string brain)
        => caller is not null ? GuestSurface.Is(caller) : GuestSurface.IsGuestPrincipal(brain);

    private bool Backed(string id) => id.ToLowerInvariant() switch
    {
        "orleans" => (Flag("OrleansDashboard:Enabled") ?? Flag("IntoChatOS:OrleansDashboard:Enabled")) == true,
        "aspire" => !string.IsNullOrWhiteSpace(configuration?["IntoChatOS:AspireDashboardUrl"]),
        "devui" => Flag("IntoChatOS:DevUI:Enabled") == true,
        _ => true,
    };

    private string? ReadSetting(string key) => configuration?[key] ?? Environment.GetEnvironmentVariable(key);

    private bool? Flag(string key) => bool.TryParse(configuration?[key], out var value) ? value : null;
}
