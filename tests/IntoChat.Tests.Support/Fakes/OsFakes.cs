using IntoChat.Capabilities.Identity;
using IntoChat.Modules.Identity.Authority;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Tests.Support.Fakes;

/// <summary>
/// Extension methods that register IntoChat module edge fakes into a <see cref="FakeSet"/>.
/// </summary>
public static class OsFakes
{
    /// <summary>
    /// Runs the production app grant store (<see cref="AppGrantHosting.AddAppGrantStore"/>) on both TestOS and Silo
    /// over an in-memory directory whose grants are <see cref="InMemoryGrantStore"/>.
    /// </summary>
    public static FakeSet Grants(this FakeSet fakes, params Grant[] initialGrants)
    {
        ArgumentNullException.ThrowIfNull(fakes);
        var store = new InMemoryGrantStore(initialGrants);
        return fakes
            .Add<InMemoryGrantStore, InMemoryGrantStore>(store)
            .Configure(services =>
            {
                services.AddAppGrantStore();
                services.TryAddSingleton<IntoChat.Capabilities.Identity.IIdentityClient>(_ =>
                    new InMemoryGrantDirectory(store));
            });
    }
}
