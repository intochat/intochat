using IntoChat.Capabilities.Identity;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using IntoChat.Modules.Identity;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Authority;

namespace IntoChat.Authority.Tests;

public sealed class IdentityFixture : BothRuntimesFixture
{
    public static TheoryData<NeuronRuntimeKind> Kinds => NeuronRuntimeKinds.Both;

    protected override IReadOnlyList<Type> Modules { get; } = [typeof(IdentityModule), typeof(IntoChat.Host.Directory.LocalDirectoryModule)];

    protected override void ConfigureTestOS(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(Options.Create(new AuthOptions
        {
            Posture = IdentityPosture.Open,
            TrustedIssuers = [new TrustedIssuer { Name = "known-issuer", Audience = "https://os.local" }],
        }));
        services.TryAddSingleton<AuthorityMirror>();
        services.TryAddSingleton<IntoChat.Host.Directory.IDirectoryChangeObserver>(sp => sp.GetRequiredService<AuthorityMirror>());
    }

    protected override void ConfigureSilo(IServiceCollection services)
    {
        services.AddJournalPayloads(typeof(Grant).Assembly);
        services.AddJournalPayloads(typeof(IdentityModule).Assembly);
        services.AddJournalPayloads(typeof(IntoChat.Host.Directory.LocalDirectoryModule).Assembly);
        // The module's signals live in its contracts assembly, which a host registers through IdentityModule.Contracts.
        services.AddJournalPayloads(typeof(IntoChat.Modules.Identity.Contracts.Accounts.IIdentityClient).Assembly);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(Options.Create(new AuthOptions
        {
            Posture = IdentityPosture.Open,
            TrustedIssuers = [new TrustedIssuer { Name = "known-issuer", Audience = "https://os.local" }],
        }));
        services.TryAddSingleton<AuthorityMirror>();
        services.TryAddSingleton<IntoChat.Host.Directory.IDirectoryChangeObserver>(sp => sp.GetRequiredService<AuthorityMirror>());
        services.TryAddSingleton<AuthorityNeurons>();
        IntoChat.Modules.Identity.Directory.OsDirectoryHosting.AddOsDirectoryPort(services);
    }
}
