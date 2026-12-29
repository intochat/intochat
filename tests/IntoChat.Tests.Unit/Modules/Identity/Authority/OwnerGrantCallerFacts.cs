using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Identity.Accounts;
using IntoChat.Identity.Authority;
using IntoChat.Identity.Directory;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Testing;
using Microsoft.Extensions.Options;

namespace IntoChat.Authority.Identity;

public sealed class OwnerGrantCallerFacts : IAsyncLifetime
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static readonly Grant Demo = Grant.Tuple("brain:owner", "app:owner/apps/demo", "owner/apps/demo", "os.notes");
    private RingZeroTestHarness _os = null!;
    private CallerAuthority _edge = null!;
    private OsIdentityDirectory _directory = null!;

    private CallerAuthority Edge => _edge;

    public async ValueTask InitializeAsync()
    {
        _os = RingZeroTestHarness.Create();
        _edge = _os.Edge;
        var mirror = new AuthorityMirror();
        _directory = new OsIdentityDirectory(
            new InMemoryIdentityDirectoryStore(),
            TimeProvider.System,
            edge: _edge,
            auth: Options.Create(new AuthOptions { Posture = IdentityPosture.Open }),
            observer: mirror);
        await new OwnerBootstrap(_directory, new OwnerBootstrapFacts.NoOpBrainBirths(), Options.Create(new AuthOptions { Posture = IdentityPosture.Open }), TimeProvider.System)
            .Execute(TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync() => _os.DisposeAsync();

    [Fact]
    public async Task GrantAsOwnerAllowsTheDirectOwner()
    {
        using var _ = Edge.Enter(Edge.Person("owner", "owner", OwnerBrain));
        var grant = await _directory.GrantAsOwner("owner", Demo);
        Assert.NotNull(grant);
        Assert.Equal("os.notes", grant.Scope);
    }

    [Fact]
    public async Task GrantAsOwnerRefusesAnAgentActingForTheOwner()
    {
        using var _ = Edge.Enter(Edge.Agent(new Actor.Person("owner", "owner"), OwnerBrain));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _directory.GrantAsOwner("owner", Demo));
    }

    [Fact]
    public async Task GrantAsOwnerRefusesABrainThePersonDoesNotOwn()
    {
        using var _ = Edge.Enter(Edge.Person("owner", "owner", OwnerBrain));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _directory.GrantAsOwner("other", Demo with { Owner = "brain:other" }));
    }

    [Fact]
    public async Task GrantAsOwnerRefusesARelayedOwner()
    {
        using var _ = Edge.Enter(Edge.RelayedPerson("owner", "owner", OwnerBrain));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _directory.GrantAsOwner("owner", Demo));
    }

    [Fact]
    public async Task RevokeAsOwnerRefusesAnotherPerson()
    {
        using var _ = Edge.Enter(Edge.Person("mallory", "mallory", OwnerBrain));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _directory.RevokeAsOwner("owner", "grant-1"));
    }
}
