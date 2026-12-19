using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

public sealed class GitHubModuleOptions : IModuleOptions
{
    public static readonly string SectionName = ModuleConfiguration.ModuleOptionsSection(new ModuleId("github"));

    [Setting] public long AppId { get; set; }
    [Setting] public string ClientId { get; set; } = "";
    [Setting] public Uri? PublicOrigin { get; set; }
    [Setting] public bool ManageAppWebhook { get; set; }

    public void Validate()
    {
    }
}
