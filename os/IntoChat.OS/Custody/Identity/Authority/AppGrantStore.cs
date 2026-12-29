using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Identity.Accounts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Identity.Authority;

public static class AppGrantHosting
{
    public static IServiceCollection AddAppGrantStore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<AuthorityMirror>();
        services.TryAddSingleton<IAppGrantStore, AppGrantStore>();
        return services;
    }
}

internal sealed class AppGrantStore(
    IIdentityClient identity,
    AuthorityMirror mirror,
    IOptions<AuthOptions>? auth = null) : IAppGrantStore
{
    public ValueTask<bool> IsAllowedAsync(Caller caller, NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.Actor is Actor.Kernel) { return ValueTask.FromResult(true); }

        if (caller.Actor is Actor.Module or Actor.Scheduler)
        {
            var scope = target.Brain.Value;
            return ValueTask.FromResult(
                string.IsNullOrEmpty(scope)
                || string.Equals(scope, caller.Brain.Value, StringComparison.Ordinal)
                || scope is ['@', ..]
                || string.Equals(scope, "system", StringComparison.Ordinal));
        }

        if (auth?.Value.Posture == IdentityPosture.Open
            && caller.Actor is Actor.Person person
            && !caller.IsApp
            && person.Principal == AccountSession.DefaultLogin
            && person.Account == AccountSession.DefaultLogin)
        {
            return ValueTask.FromResult(true);
        }

        var request = new CallRequest
        {
            TargetNeuron = $"{target.Type}/{target.Brain.Value}/{target.Key}",
            Operation = $"{NeuronProxy.ContractName(call.Contract)}.{call.Method}",
            TargetScope = target.Brain.Value,
            EnforceTarget = true,
        };

        var (decided, mirrored) = mirror.TryDecide(caller, request);
        if (decided && mirrored is { Allowed: true }) { return ValueTask.FromResult(true); }

        return DecideRemoteAsync(caller, request, cancellationToken);
    }

    private async ValueTask<bool> DecideRemoteAsync(Caller caller, CallRequest request, CancellationToken cancellationToken)
    {
        var decision = await identity.Authorize(caller, request).WaitAsync(cancellationToken).ConfigureAwait(true);
        return decision is { Allowed: true };
    }
}
