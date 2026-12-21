using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

public sealed class PlaywrightModuleOptions : IModuleOptions
{
    public string[] AppOrigins { get; set; } = [];
    public string? ChromiumExecutablePath { get; set; }
    public int MaxManagedAccounts { get; set; } = 8;
    public int MaxManagedSessionsPerAccount { get; set; } = 4;
    public TimeSpan ManagedSessionIdleTimeout { get; set; } = TimeSpan.FromMinutes(5);
    public bool PreferCloudSkyDive { get; set; }

    public void Validate()
    {
        if (MaxManagedAccounts is < 1 or > 64 || MaxManagedSessionsPerAccount is < 1 or > 16
            || ManagedSessionIdleTimeout < TimeSpan.FromSeconds(1) || ManagedSessionIdleTimeout > TimeSpan.FromHours(1))
        {
            throw new ArgumentException("Managed browser limits are outside the supported range.");
        }
        foreach (var origin in AppOrigins)
        {
            if (!HttpsEndpoint.TryParseHttp(origin, out var uri)
                || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new ArgumentException($"App origin '{origin}' must be a bare http(s) origin.");
            }
        }
    }

    internal bool IsAppPage(string? url)
        => HttpsEndpoint.TryParseHttp(url, out var uri)
            && AppOrigins.Any(origin => Uri.TryCreate(origin, UriKind.Absolute, out var allowed)
                && Uri.Compare(uri, allowed, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0);
}
