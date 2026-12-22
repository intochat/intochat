using System.Security.Claims;
using System.Text.Encodings.Web;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal sealed class BrainBirths(AuthorityNeurons neurons, EdgeAuthority edge) : IBrainBirths
{
    public async Task<Member> Born(BrainProvision provision)
    {
        ArgumentNullException.ThrowIfNull(provision);
        var owner = provision.Member;
        var scopeId = BrainScope.Create(owner.AccountId, owner.BrainId).Id;
        using (edge.Enter(edge.Kernel(new BrainId(scopeId))))
        {
            await neurons.Brain(scopeId).Create(new Owner(owner.AccountId));
        }

        return owner;
    }

    public async Task<Member> BornEphemeral(Member owner, BrainResidency.Ephemeral residency)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(residency);
        using (edge.Enter(edge.Kernel(new BrainId(owner.BrainId))))
        {
            await neurons.Brain(owner.BrainId).Create(new Owner(owner.AccountId));
        }

        return owner;
    }
}

internal sealed class BrainOwnerDispatch(IIdentityClient identity, EdgeAuthority edge) : IBrainOwnerDispatch
{
    public Task<bool> RunAsync(string brainId, string originKey, Func<Task> work, object? trace = null, CancellationToken cancellationToken = default)
        => RunAsync(brainId, originKey, work, trace as Trace, cancellationToken);

    public async Task<bool> RunAsync(string brainId, string originKey, Func<Task> work, Trace? trace, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentException.ThrowIfNullOrWhiteSpace(originKey);
        cancellationToken.ThrowIfCancellationRequested();
        if (!BrainScope.IsValidId(brainId) || !BrainKey.BelongsTo(originKey, brainId))
        {
            throw new UnauthorizedAccessException("The work origin must belong to its target brain.");
        }

        if (await BrainOwners.VerifiedOwnerAsync(identity, brainId, cancellationToken) is not { } owner) { return false; }
        if (trace is not null && (trace.BrainId != brainId || trace.PayerAccountId != owner.AccountId))
        {
            throw new UnauthorizedAccessException("The resumed work does not belong to the persisted brain owner.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var traceScope = TraceContext.Enter(trace ?? TraceContext.Begin(owner.AccountId, brainId, TraceContext.OriginOf(brainId, originKey))
            with
        { TraceId = Guid.NewGuid().ToString("N") });
        using var caller = edge.Enter(edge.Scheduler(new BrainId(brainId)));
        await work();
        return true;
    }
}

internal sealed class OwnerBootstrap(IIdentityClient identity, IBrainBirths births, IOptions<AuthOptions> options, TimeProvider clock) : IStartupTask
{
    public async Task Execute(CancellationToken cancellationToken)
    {
        var auth = options.Value;
        var principal = auth.Posture == IdentityPosture.Open ? AccountSession.DefaultLogin : auth.Username;
        if (string.IsNullOrWhiteSpace(principal) || (auth.Posture != IdentityPosture.Open && string.IsNullOrEmpty(auth.Password))) { return; }

        await identity.EnsureAccount(new Account { AccountId = principal, OwnerPrincipalId = principal, Name = principal, CreatedAt = clock.GetUtcNow() });
        var provision = await identity.EnsureBrain(new Member
        {
            PrincipalId = principal,
            AccountId = principal,
            BrainId = AccountSession.DefaultLogin,
            Role = MemberRole.Owner,
            DisplayName = principal,
            JoinedAt = clock.GetUtcNow(),
        });
        await births.Born(provision);
    }
}

[Alias("identity.principal-credential-grain")]
internal interface IPrincipalCredential : IGrainWithStringKey
{
    Task<string?> Hash();
    Task<bool> TryCreate(string hash);
    Task Rehash(string hash);
    Task Remove(string hash);
}

[GrainType("identity.principal-credential")]
internal sealed class PrincipalCredentialGrain(
    [PersistentState("credential", IntoChatOSNames.PlatformGrainStorage)] IPersistentState<PrincipalCredentialState> store)
    : Grain, IPrincipalCredential
{
    public Task<string?> Hash() => Task.FromResult(store.State.Hash);

    public async Task<bool> TryCreate(string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        if (store.State.Hash is not null) { return false; }
        store.State.Hash = hash;
        await store.WriteStateAsync();
        return true;
    }

    public async Task Remove(string hash)
    {
        if (store.State.Hash != hash) { return; }
        await store.ClearStateAsync();
    }

    public async Task Rehash(string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        if (store.State.Hash is null) { return; }
        store.State.Hash = hash;
        await store.WriteStateAsync();
    }
}

[GenerateSerializer, Alias("identity.principal-credential-state")]
internal sealed class PrincipalCredentialState
{
    [Id(0)] public string? Hash { get; set; }
}

internal abstract class IntoChatSchemeHandlerBase(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected sealed override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    internal static AuthenticationTicket CreateTicket(string principalId, string accountId, string brainId, string scheme)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(SessionClaims.Principal, principalId),
            new Claim(SessionClaims.Account, accountId),
            new Claim(SessionClaims.Brain, brainId),
        ], scheme);
        return new AuthenticationTicket(new ClaimsPrincipal(identity), scheme);
    }
}

internal sealed class LocalEdgeAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, Edge.CallerProofs proofs)
    : IntoChatSchemeHandlerBase(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(Prove());

    private AuthenticateResult Prove()
    {
        if (proofs.Prove(Context) is not { Caller.For: { } person } session)
        {
            return AuthenticateResult.NoResult();
        }

        var ticket = CreateTicket(person.Principal, person.Account, session.Caller.Brain.Value, Scheme.Name);
        if (ticket.Principal.Identity is ClaimsIdentity identity)
        {
            identity.AddClaim(new Claim(Edge.EdgeSession.ProofClaim, session.Proof));
        }

        return AuthenticateResult.Success(ticket);
    }
}
