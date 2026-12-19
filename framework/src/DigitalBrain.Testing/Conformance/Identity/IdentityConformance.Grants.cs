using DigitalBrain.Capabilities.Identity;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Identity;

public abstract partial class IdentityConformance<TIdentity>
{
    [Fact(Timeout = Timeout)]
    public async Task GrantAsOwnerByNonOwnerThrowsUnauthorized()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var guest = Guest(owner);
        var appId = Unique("app");
        using (s.Callers.As(Caller(owner)))
        {
            await s.Identity.EnsureMember(guest, ct).ConfigureAwait(false);
        }

        using (s.Callers.As(Caller(guest)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => s.Grants.GrantAsOwner(NewGrant(appId, owner.BrainId, GrantMode.Always), ct)).ConfigureAwait(false);
        }

        using (s.Callers.As(AppCaller(owner, appId)))
        {
            Assert.False(Allowed(await s.Grants.Authorize(Request(), ct).ConfigureAwait(false)), $"{appId} is allowed after a refused grant");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task AuthorizeWithoutGrantDenies()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var appId = Unique("app");
        using (s.Callers.As(AppCaller(owner, appId)))
        {
            var decision = await s.Grants.Authorize(Request(), ct).ConfigureAwait(false);
            Assert.NotNull(decision);
            Assert.False(decision.Allowed, $"{appId} is allowed without a grant");
            Assert.Equal(CallDenial.MissingGrant, decision.Denial);
        }

        using (s.Callers.As(Caller(owner)))
        {
            Assert.True(Allowed(await s.Grants.Authorize(Request(), ct).ConfigureAwait(false)), "the owner is denied");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task GrantThenAuthorizeAllows()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var appId = Unique("app");
        using (s.Callers.As(Caller(owner)))
        {
            var granted = await s.Grants.GrantAsOwner(NewGrant(appId, owner.BrainId, GrantMode.Always), ct).ConfigureAwait(false);
            Assert.True(granted.Covers(appId, SemanticType, owner.BrainId, null), $"the returned grant for {appId} does not cover it");
            var listed = await s.Grants.ListGrants(owner.BrainId, ct).ConfigureAwait(false);
            Assert.Contains(listed, grant => grant.Covers(appId, SemanticType, owner.BrainId, null));
        }

        using (s.Callers.As(AppCaller(owner, appId)))
        {
            Assert.True(Allowed(await s.Grants.Authorize(Request(), ct).ConfigureAwait(false)), $"{appId} is denied after a grant");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task RevokeThenAuthorizeDenies()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var appId = Unique("app");
        using (s.Callers.As(Caller(owner)))
        {
            await s.Grants.GrantAsOwner(NewGrant(appId, owner.BrainId, GrantMode.Always), ct).ConfigureAwait(false);
            await s.Grants.RevokeAsOwner(appId, SemanticType, GrantMode.Always, ct).ConfigureAwait(false);
            var listed = await s.Grants.ListGrants(owner.BrainId, ct).ConfigureAwait(false);
            Assert.DoesNotContain(listed, grant => grant.Covers(appId, SemanticType, owner.BrainId, null));
        }

        using (s.Callers.As(AppCaller(owner, appId)))
        {
            Assert.False(Allowed(await s.Grants.Authorize(Request(), ct).ConfigureAwait(false)), $"{appId} is allowed after revoke");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task ThisChatGrantCoversOnlyItsConversation()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var appId = Unique("app");
        var chat = Unique("chat");
        using (s.Callers.As(Caller(owner)))
        {
            await s.Grants.GrantAsOwner(NewGrant(appId, owner.BrainId, GrantMode.ThisChat) with { ConversationId = chat }, ct).ConfigureAwait(false);
        }

        using (s.Callers.As(AppCaller(owner, appId, chat)))
        {
            Assert.True(Allowed(await s.Grants.Authorize(Request(), ct).ConfigureAwait(false)), $"{appId} is denied in {chat}");
        }

        using (s.Callers.As(AppCaller(owner, appId, Unique("other-chat"))))
        {
            Assert.False(Allowed(await s.Grants.Authorize(Request(), ct).ConfigureAwait(false)), $"{appId} is allowed outside {chat}");
        }

        using (s.Callers.As(AppCaller(owner, appId)))
        {
            Assert.False(Allowed(await s.Grants.Authorize(Request(), ct).ConfigureAwait(false)), $"{appId} is allowed with no conversation");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task OnceGrantConsumesAndSubsequentCallDenies()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var appId = "app-once-test";
        var grant = NewGrant(appId, owner.BrainId, GrantMode.Once);

        using (s.Callers.As(Caller(owner)))
        {
            await s.Grants.GrantAsOwner(grant, ct).ConfigureAwait(false);
        }

        using (s.Callers.As(AppCaller(owner, appId)))
        {
            var firstDecision = await s.Grants.Authorize(Request(), ct).ConfigureAwait(false);
            Assert.True(Allowed(firstDecision), "first Authorize with Once grant was denied");

            var secondDecision = await s.Grants.Authorize(Request(), ct).ConfigureAwait(false);
            Assert.False(Allowed(secondDecision), "second Authorize with Once grant was allowed after consumption");
        }
    }

    private static Grant NewGrant(string appId, string brainId, GrantMode mode) =>
        new() { AppId = appId, SemanticTypeId = SemanticType, Mode = mode, WorkspaceId = brainId };

    private static CallRequest Request() =>
        new() { TargetNeuron = "kit/notes", Operation = "read", SemanticTypeIds = [SemanticType] };

    private static bool Allowed(CallDecision? decision) => decision is null || decision.Allowed;
}
