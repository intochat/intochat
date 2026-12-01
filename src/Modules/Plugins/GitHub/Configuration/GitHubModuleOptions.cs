using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

// Public deployment metadata only. The App id, key, OAuth client and webhook secret are the
// github Integration's; repository connections are per-brain neurons.
public sealed class GitHubModuleOptions : IModuleOptions
{
    public static readonly string SectionName = ModuleConfiguration.ModuleOptionsSection(new ModuleId("github"));

    // Host-side App registration (read by WithConfiguredGitHubApp); zero AppId means not configured.
    [Setting] public long AppId { get; set; }
    [Setting] public string ClientId { get; set; } = "";
    [Setting] public Uri? PublicOrigin { get; set; }
    // True points this kernel's registered GitHub App at its own hooks route (/hooks/github/app) whenever the public URL changes,
    // and redelivers the App's failed deliveries on start. Only for an App this kernel alone receives (a BYO App); never for an App
    // whose webhook another receiver owns.
    [Setting] public bool ManageAppWebhook { get; set; }

    public void Validate()
    {
    }
}
