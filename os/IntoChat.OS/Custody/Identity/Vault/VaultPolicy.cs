using IntoChat.Access;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Host.Vault;

public static class VaultPolicy
{
    public static string? VaultOwner(Caller? caller) => caller?.Actor switch
    {
        Actor.Person person => person.Principal,
        Actor.Agent agent => agent.For.Principal,
        Actor.App app => app.For.Principal,
        Actor.Module module => module.Id,
        _ => null,
    };

    public static string? RedactionOwner(Caller? caller) => caller?.Actor switch
    {
        Actor.Person person => person.Principal,
        Actor.Agent agent => agent.For.Principal,
        Actor.Module module => module.Id,
        Actor.Kernel when !string.IsNullOrWhiteSpace(caller.Brain.Value) => caller.Brain.Value,
        _ => null,
    };

    public static bool IsAppCaller(Caller? caller) => caller?.Actor is Actor.App
        || (caller?.Actor is Actor.Person person && AppPrincipal.IsApp(person.Principal));
    public static bool IsKernel(Caller? caller) => caller?.Actor is Actor.Kernel;

    public static bool CanStore(Caller? caller, string owner)
    {
        if (caller is null || string.IsNullOrWhiteSpace(owner)) { return false; }
        return caller.Actor switch
        {
            Actor.Kernel => true,
            Actor.Person person => CanPersonMutate(caller, person, owner),
            Actor.Module module => string.Equals(module.Id, owner, StringComparison.Ordinal),
            _ => false,
        };
    }

    public static bool CanRemove(Caller? caller, string owner)
    {
        if (caller is null || string.IsNullOrWhiteSpace(owner)) { return false; }
        return caller.Actor switch
        {
            Actor.Kernel => true,
            Actor.Person person => CanPersonMutate(caller, person, owner),
            Actor.Module module => string.Equals(module.Id, owner, StringComparison.Ordinal),
            _ => false,
        };
    }

    public static bool CanList(Caller? caller, string owner)
    {
        if (caller is null || string.IsNullOrWhiteSpace(owner)) { return false; }
        return caller.Actor switch
        {
            Actor.Kernel => true,
            Actor.Person person => OwnsScope(caller, person, owner),
            Actor.Module module => string.Equals(module.Id, owner, StringComparison.Ordinal),
            _ => false,
        };
    }

    public static bool CanResolve(Caller? caller, string owner) => caller is not null && !string.IsNullOrWhiteSpace(owner) && caller.Actor is Actor.Kernel;
    public static bool CanReadValues(Caller? caller) => caller?.Actor is Actor.Kernel;

    private static bool CanPersonMutate(Caller caller, Actor.Person person, string owner)
        => caller.CanInvokePersonOnly(caller.Brain) && OwnsScope(caller, person, owner);

    private static bool OwnsScope(Caller caller, Actor.Person person, string owner) =>
        string.Equals(person.Principal, owner, StringComparison.Ordinal)
        || string.Equals(caller.Brain.Value, owner, StringComparison.Ordinal);
}
