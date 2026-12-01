using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;

namespace IntoChat.OS.Modules.Linear;

// Public endpoints only. The OAuth client is the linear Integration's.
public sealed class LinearOptions : IModuleOptions
{
    public static readonly string SectionName = ModuleConfiguration.ModuleOptionsSection(new ModuleId(LinearModule.ManifestName));

    [Setting] public Uri ApiUrl { get; set; } = new("https://api.linear.app/graphql");
    [Setting] public string McpUrl { get; set; } = "https://mcp.linear.app/mcp";
    // How a desktop signs in with OAuth: "cloud-broker" (IntoChat Cloud holds the code exchange and hands the tokens back) when
    // the desktop is linked to the cloud; a kernel without a cloud link, or "loopback" here, signs in as a public PKCE client on
    // its own callback, so a local-only install keeps Linear.
    [Setting] public string SignIn { get; set; } = CloudBrokerSignIn;

    public const string LoopbackSignIn = "loopback";
    public const string CloudBrokerSignIn = "cloud-broker";

    public void Validate()
    {
        if (!ApiUrl.IsAbsoluteUri) { throw new ArgumentException("The Linear API URL must be absolute."); }
        if (!Uri.TryCreate(McpUrl, UriKind.Absolute, out var mcp) || mcp.Scheme is not ("https" or "http"))
        { throw new ArgumentException("The Linear MCP URL must be an absolute HTTP(S) URL."); }
        if (SignIn is not (LoopbackSignIn or CloudBrokerSignIn)) { throw new ArgumentException("Linear SignIn is loopback or cloud-broker."); }
    }
}
