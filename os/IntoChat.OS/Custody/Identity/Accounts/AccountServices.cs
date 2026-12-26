using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Compute;
using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Identity.Accounts;

internal sealed class BrainBirths(AuthorityNeurons neurons, CallerAuthority edge) : IBrainBirths
{
    public async Task<Member> Born(BrainProvision provision)
    {
        ArgumentNullException.ThrowIfNull(provision);
        var owner = provision.Member;
        var scopeId = new BrainId(owner.BrainId).Value;
        using (edge.Enter(edge.Kernel(new BrainId(scopeId))))
        {
            await neurons.Brain(scopeId).Create(new Owner(owner.AccountId));
        }

        return owner;
    }
}

internal sealed class BrainOwnerDispatch(IIdentityClient identity, CallerAuthority edge) : IBrainOwnerDispatch
{
    public Task<bool> RunAsync(string brainId, string originKey, Func<Task> work, object? trace = null, CancellationToken cancellationToken = default)
        => RunAsync(brainId, originKey, work, trace as Trace, cancellationToken);

    public async Task<bool> RunAsync(string brainId, string originKey, Func<Task> work, Trace? trace, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentException.ThrowIfNullOrWhiteSpace(originKey);
        cancellationToken.ThrowIfCancellationRequested();
        if (!BrainId.IsValid(brainId) || !BrainExtensions.BelongsTo(originKey, brainId))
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

internal sealed class OwnerBootstrap(IIdentityClient identity, IBrainBirths births, IOptions<AuthOptions> options, TimeProvider clock) : IHostedLifecycleService
{
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken cancellationToken) => Execute(cancellationToken);
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task Execute(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

internal interface IPrincipalCredential
{
    Task<string?> Hash();
    Task<bool> TryCreate(string hash);
    Task Rehash(string hash);
    Task Remove(string hash);
}

internal sealed class PrincipalCredentialState
{
    public string? Hash { get; set; }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PrincipalCredentialState))]
internal sealed partial class PrincipalCredentialJson : JsonSerializerContext;

internal sealed class StateStorePrincipalCredentialStore
{
    private readonly ConcurrentDictionary<string, string> _fallback = new(StringComparer.Ordinal);

    public IPrincipalCredential For(string principalId) => new BoundCredential(this, principalId);

    private Task<string?> ReadHashAsync(string principalId)
        => Task.FromResult(_fallback.TryGetValue(principalId, out var h) ? h : null);

    private Task<bool> TryCreateAsync(string principalId, string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        return Task.FromResult(_fallback.TryAdd(principalId, hash));
    }

    private Task RehashAsync(string principalId, string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        _fallback.AddOrUpdate(principalId, static (_, h) => h, static (_, _, h) => h, hash);
        return Task.CompletedTask;
    }

    private Task RemoveAsync(string principalId, string hash)
    {
        _fallback.TryRemove(new KeyValuePair<string, string>(principalId, hash));
        return Task.CompletedTask;
    }

    private sealed class BoundCredential(StateStorePrincipalCredentialStore store, string principalId) : IPrincipalCredential
    {
        public Task<string?> Hash() => store.ReadHashAsync(principalId);
        public Task<bool> TryCreate(string hash) => store.TryCreateAsync(principalId, hash);
        public Task Rehash(string hash) => store.RehashAsync(principalId, hash);
        public Task Remove(string hash) => store.RemoveAsync(principalId, hash);
    }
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

internal sealed class LocalCallerAuthHandler(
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
            identity.AddClaim(new Claim(Edge.CallerSession.ProofClaim, session.Proof));
        }

        return AuthenticateResult.Success(ticket);
    }
}
