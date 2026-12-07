namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

// The deployment's HTTP identity. The platform binds it in the silo; the AppHost projects the
// same keys to every resource that serves or shares the session, so silo and clients agree.
public sealed class IdentityHostOptions
{
    public const string SectionName = "IntoChatOS:Identity";

    public static string Key(string property) => SectionName + ":" + property;

    public string CookieName { get; set; } = "os.session";
    public string ProtectionApplicationName { get; set; } = "os.v1";
    public string ProtectionContainerName { get; set; } = "os-protection-v1";

    // false unmaps POST /identity/register and /identity/login (and drops them from the anonymous list)
    // so another module can own sign-in; session, logout, brains and grants stay. Whatever this says, the kernel itself
    // never maps /identity/register on a listener beyond loopback (NetworkSignIn).
    public bool BuiltInPasswordEndpoints { get; set; } = true;

    public bool Validate() => !string.IsNullOrWhiteSpace(CookieName)
        && !string.IsNullOrWhiteSpace(ProtectionApplicationName)
        && !string.IsNullOrWhiteSpace(ProtectionContainerName);
}
