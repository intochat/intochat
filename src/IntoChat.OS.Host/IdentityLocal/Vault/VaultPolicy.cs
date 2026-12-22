using DigitalBrain.Access;

namespace DigitalBrain.Identity.Local.Vault;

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

    public static bool IsAppCaller(Caller? caller) => caller?.Actor is Actor.App;
    public static bool IsKernel(Caller? caller) => caller?.Actor is Actor.Kernel;

    public static bool CanStore(Caller? caller, string owner)
    {
        if (caller is null || string.IsNullOrWhiteSpace(owner)) { return false; }
        return caller.Actor switch
        {
            Actor.Kernel => true,
            Actor.Person person => caller.IsPersonInPerson(caller.Brain) && string.Equals(person.Principal, owner, StringComparison.Ordinal),
            Actor.Agent agent => string.Equals(agent.For.Principal, owner, StringComparison.Ordinal),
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
            Actor.Person person => caller.IsPersonInPerson(caller.Brain) && string.Equals(person.Principal, owner, StringComparison.Ordinal),
            Actor.Module module => string.Equals(module.Id, owner, StringComparison.Ordinal),
            _ => false,
        };
    }

    public static bool CanResolve(Caller? caller, string owner) => caller is not null && !string.IsNullOrWhiteSpace(owner) && caller.Actor is Actor.Kernel;
    public static bool CanReadValues(Caller? caller) => caller?.Actor is Actor.Kernel;
}
