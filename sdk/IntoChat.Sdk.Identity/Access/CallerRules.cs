using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Access;
using System.Diagnostics.CodeAnalysis;

namespace IntoChat.Sdk.Identity.Access;

public static class CallerRules
{
    public static bool IsKernel(Caller? caller) => caller?.Actor is Actor.Kernel;

    public static string? ActsFor(Caller? caller) => caller?.Actor switch
    {
        Actor.Person person => person.Principal,
        Actor.App app => app.For.Principal,
        Actor.Agent agent => agent.For.Principal,
        _ => null,
    };

    public static bool IsGuest(Caller? caller)
        => caller?.Actor is Actor.App { Key: "guest", For.Principal: var principal }
            && principal.StartsWith("try-", StringComparison.Ordinal)
            && string.Equals(caller.Brain.Value, principal, StringComparison.Ordinal);

    public static bool IsApp(Caller? caller, [NotNullWhen(true)] out string? key)
    {
        if (caller?.Actor is Actor.App app && !IsGuest(caller))
        {
            key = app.Key;
            return true;
        }

        key = null;
        return false;
    }
}
