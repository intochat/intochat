using DigitalBrain.Access;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Apps;

public sealed class AppVisibilityPolicy(IConfiguration? configuration = null)
{
    public const string DeveloperCategory = "Developer";
    public const string DeveloperModeKey = "IntoChatOS:DeveloperMode";

    public bool Visible(string id, string? category, Caller? caller, string brain)
    {
        if (string.IsNullOrWhiteSpace(id)) { return false; }

        if (string.Equals(id, "installer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "os-installer", StringComparison.OrdinalIgnoreCase))
        {
            return IsInstallerBoot();
        }

        if (IsGuest(caller, brain) && (IsAdminTool(id) || IsInfrastructureCategory(category))) { return false; }
        if (!LocalBacked(id)) { return false; }
        if (string.Equals(id, "aspire", StringComparison.OrdinalIgnoreCase) && !Backed(id)) { return false; }
        return true;
    }

    private static bool IsAdminTool(string id) => id.ToLowerInvariant() switch
    {
        "aspire" or "devui" or "orleans" or "settings" or "installer" or "os-installer" => true,
        _ => false,
    };

    private static bool IsInfrastructureCategory(string? category)
        => string.Equals(category, "System", StringComparison.OrdinalIgnoreCase)
        || string.Equals(category, "Observability", StringComparison.OrdinalIgnoreCase)
        || string.Equals(category, "Developer", StringComparison.OrdinalIgnoreCase);

    private bool IsInstallerBoot()
    {
        if (Flag("IntoChatOS:LiveIso") == true) { return true; }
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

    private string? ReadSetting(string key)
        => configuration?[key] ?? Environment.GetEnvironmentVariable(key);

    private bool? Flag(string key)
        => bool.TryParse(configuration?[key], out var value) ? value : null;
}
