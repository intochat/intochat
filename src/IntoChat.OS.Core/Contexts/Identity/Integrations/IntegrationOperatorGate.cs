using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Accounts;

namespace IntoChat.OS.Modules.Identity.Integrations;

internal static class IntegrationOperatorGate
{
    // Deployment registrations belong to the operator; a per-account Owner role is not that.
    // The operator is the Basic bootstrap credential when one is configured, the synthetic owner
    // in the Open posture, and nobody in a Secured deployment without a bootstrap credential.
    public static bool Allows(Caller? caller, AuthOptions auth)
    {
        ArgumentNullException.ThrowIfNull(auth);
        // A person at the authenticated edge themselves, acting in the brain the edge stamped: not an agent, an app, a relay for
        // them or a person of another brain. The operator is a deployment role, not a standing in that brain.
        if (caller is not { Actor: Actor.Person person } || !caller.IsPersonInPerson(caller.Brain))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(auth.Username) && !string.IsNullOrEmpty(auth.Password))
        {
            return string.Equals(person.Principal, auth.Username, StringComparison.Ordinal);
        }

        return auth.Posture == IdentityPosture.Open
            && string.Equals(person.Principal, AccountSession.DefaultLogin, StringComparison.Ordinal);
    }
}
