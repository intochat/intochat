using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Grants;

public static class GrantAdmissionHosting
{
    public static IServiceCollection AddGrantAdmission(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<AuthorityMirror>();
        services.TryAddSingleton<IGrantPolicySource, GrainGrantPolicySource>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAccessAdmissionStage, GrantAccessAdmissionStage>());
        return services;
    }
}

public interface IGrantPolicySource
{
    ValueTask<CallDecision?> AuthorizeAsync(Caller? caller, CallRequest request, CancellationToken cancellationToken);
}

internal sealed class GrainGrantPolicySource(IIdentityClient identity, AuthorityMirror mirror, IOptions<AuthOptions>? auth = null) : IGrantPolicySource
{
    public ValueTask<CallDecision?> AuthorizeAsync(Caller? caller, CallRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (caller is null) { return ValueTask.FromResult<CallDecision?>(CallDecision.Deny(CallDenial.NotAuthenticated, "The request carries no caller.")); }
        if (caller.Actor is Actor.Kernel) { return ValueTask.FromResult<CallDecision?>(CallDecision.Allow()); }
        if (caller.Actor is Actor.Module or Actor.Scheduler) { return AuthorizeModuleCaller(caller, request); }

        if (auth?.Value.Posture == IdentityPosture.Open
            && caller.Actor is Actor.Person person
            && person.Principal == AccountSession.DefaultLogin
            && person.Account == AccountSession.DefaultLogin)
        {
            return ValueTask.FromResult<CallDecision?>(CallDecision.Allow());
        }

        return Decide(caller, request, cancellationToken);
    }

    private static ValueTask<CallDecision?> AuthorizeModuleCaller(Caller caller, CallRequest request)
    {
        var allowed = string.IsNullOrEmpty(request.TargetScope)
            || string.Equals(request.TargetScope, caller.Brain.Value, StringComparison.Ordinal)
            || request.TargetScope is ['@', ..]
            || string.Equals(request.TargetScope, "system", StringComparison.Ordinal);
        return ValueTask.FromResult<CallDecision?>(allowed
            ? CallDecision.Allow()
            : CallDecision.Deny(CallDenial.OutsideWorkspace, "A module caller may not cross into another brain."));
    }

    private async ValueTask<CallDecision?> Decide(Caller caller, CallRequest request, CancellationToken cancellationToken)
    {
        var (decided, mirrored) = mirror.TryDecide(caller, request);
        if (decided && mirrored is { Allowed: true } && !Provisions(caller, mirrored)) { return mirrored; }
        var decision = await identity.Authorize(caller, request).WaitAsync(cancellationToken);
        if (decision is not { Denial: CallDenial.OutsideWorkspace } || !ActsForOpenOwner(caller)
            || await identity.Membership(caller.Brain.Value, AccountSession.DefaultLogin).WaitAsync(cancellationToken) is not null)
        {
            return decision;
        }

        try
        {
            await identity.ProvisionOwner(new Member
            {
                PrincipalId = AccountSession.DefaultLogin,
                AccountId = AccountSession.DefaultLogin,
                BrainId = caller.Brain.Value,
                Role = MemberRole.Owner,
                DisplayName = AccountSession.DefaultLogin,
            }).WaitAsync(cancellationToken);
        }
        catch (InvalidOperationException) { return decision; }

        return await identity.Authorize(caller, request).WaitAsync(cancellationToken);
    }

    private bool Provisions(Caller caller, CallDecision? decision)
        => decision is { Denial: CallDenial.OutsideWorkspace } && ActsForOpenOwner(caller);

    private bool ActsForOpenOwner(Caller caller)
        => auth?.Value.Posture == IdentityPosture.Open && caller.For?.Account == AccountSession.DefaultLogin;
}
