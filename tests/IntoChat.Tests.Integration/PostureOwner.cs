using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Tests;

// The brain's owner, for facts that raise or clear the security posture interrupt: only the owner or the platform may, so a
// fixture that writes it as a person names that person's account the owner of every brain it hosts.
internal static class PostureOwner
{
    // The account runtime.As(Who.Person) stamps by default.
    public const string Account = "person";

    public static IServiceCollection OwnedBy(this IServiceCollection services, string account = Account)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.RemoveAll<IBrainOwners>();
        return services.AddSingleton<IBrainOwners>(new Owners(account));
    }

    private sealed class Owners(string account) : IBrainOwners
    {
        public Task<string?> OwnerAccount(DigitalBrain.BrainId brain, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(account);
    }
}
