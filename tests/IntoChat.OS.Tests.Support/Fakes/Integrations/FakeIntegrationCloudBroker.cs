using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using IntoChat.OS.Modules.Integrations;

namespace IntoChat.OS.Tests.Fakes.Integrations;

// IntoChat Cloud's integrations broker as a desktop sees it, in memory: hook registrations answer the repositories asked for
// (or the fake's installation repositories), catch-ups count, refreshes answer Next, installation tokens answer a bot token, and a
// brokered sign-in completes once CompleteSignIn says the browser came back.
public sealed class FakeIntegrationCloudBroker : IIntegrationCloudBroker
{
    private readonly Lock _gate = new();
    private readonly List<GitHubHookRegistration> _registrations = [];
    private readonly List<long> _unregistered = [];
    private readonly List<(long InstallationId, DateTimeOffset Since)> _catchUps = [];
    private readonly List<string> _refreshes = [];
    private readonly List<BrokerInstallationTokenRequest> _installationTokens = [];
    private readonly Dictionary<string, (string Challenge, BrokerTokens? Tokens)> _signIns = new(StringComparer.Ordinal);

    public BrokerTokens? NextRefresh { get; set; }

    public string BotToken { get; set; } = "ghs_" + new string('b', 36);

    public bool Available { get; set; } = true;

    // The repositories the fake's installation reaches; a registration naming none gets these.
    public long[] InstallationRepositories { get; set; } = [];

    public GitHubHookRegistration[] Registrations { get { lock (_gate) { return [.. _registrations]; } } }

    public long[] Unregistered { get { lock (_gate) { return [.. _unregistered]; } } }

    public (long InstallationId, DateTimeOffset Since)[] CatchUps { get { lock (_gate) { return [.. _catchUps]; } } }

    public string[] Refreshes { get { lock (_gate) { return [.. _refreshes]; } } }

    public BrokerInstallationTokenRequest[] InstallationTokens { get { lock (_gate) { return [.. _installationTokens]; } } }

    public ValueTask<bool> IsAvailableAsync(CancellationToken ct = default) => ValueTask.FromResult(Available);

    public Task<GitHubHookRegistered> RegisterGitHubHookAsync(GitHubHookRegistration registration, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _registrations.Add(registration);
            return Task.FromResult(new GitHubHookRegistered(registration.InstallationId, registration.HookUrl,
                registration.RepositoryIds ?? InstallationRepositories));
        }
    }

    public Task<bool> UnregisterGitHubHookAsync(long installationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _unregistered.Add(installationId);
            return Task.FromResult(_registrations.Any(r => r.InstallationId == installationId));
        }
    }

    public Task<int> CatchUpGitHubAsync(long installationId, DateTimeOffset since, CancellationToken ct = default)
    {
        lock (_gate) { _catchUps.Add((installationId, since)); }
        return Task.FromResult(0);
    }

    public Task<BrokerTokens> RefreshTokenAsync(string service, string refreshToken, CancellationToken ct = default)
    {
        lock (_gate) { _refreshes.Add($"{service}|{refreshToken}"); }
        return NextRefresh is { } next ? Task.FromResult(next) : throw new HttpRequestException("refused", null, HttpStatusCode.BadRequest);
    }

    // Revocations the broker was asked for (service, token, hint), and what the cloud answers them.
    public List<(string Service, string Token, string Hint)> RevokedTokens { get; } = [];

    public BrokerRevocation RevokeAnswer { get; set; } = BrokerRevocation.Revoked;

    // When set, answers each revocation instead of RevokeAnswer.
    public Func<BrokerTokenRevokeRequest, BrokerRevocation>? RevokeAnswerFor { get; set; }

    public Task<BrokerRevocation> RevokeTokenAsync(string service, BrokerTokenRevokeRequest request, CancellationToken ct = default)
    {
        lock (_gate) { RevokedTokens.Add((service, request.Token, request.TokenTypeHint)); }
        return Task.FromResult(RevokeAnswerFor?.Invoke(request) ?? RevokeAnswer);
    }

    public Task<BrokerInstallationToken> InstallationTokenAsync(BrokerInstallationTokenRequest request, CancellationToken ct = default)
    {
        lock (_gate) { _installationTokens.Add(request); }
        return Task.FromResult(new BrokerInstallationToken(BotToken, DateTimeOffset.UtcNow.AddHours(1), request.RepositoryIds));
    }

    public Task<BrokerOAuthStart> StartOAuthAsync(string service, BrokerOAuthStartRequest request, CancellationToken ct = default)
    {
        var state = "state-" + Guid.NewGuid().ToString("N");
        lock (_gate)
        {
            _signIns[state] = (request.CodeChallenge, null);
            SignInScopes = request.Scopes ?? [];
        }
        return Task.FromResult(new BrokerOAuthStart(state, $"https://linear.app/oauth/authorize?state={state}", DateTimeOffset.UtcNow.AddMinutes(10)));
    }

    // The browser came back: Complete now answers these tokens, but only for the verifier whose S256 challenge started the flow.
    public void CompleteSignIn(string state, BrokerTokens tokens)
    {
        lock (_gate) { _signIns[state] = (_signIns[state].Challenge, tokens); }
    }

    // The scopes the last brokered sign-in asked for.
    public string[] SignInScopes { get; private set; } = [];

    public string[] PendingSignIns { get { lock (_gate) { return [.. _signIns.Keys]; } } }

    public Task<BrokerTokens?> CompleteOAuthAsync(string service, BrokerOAuthCompleteRequest request, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_signIns.TryGetValue(request.State, out var flow)) { throw new HttpRequestException("unknown_state", null, HttpStatusCode.NotFound); }
            var challenge = Base64Url.EncodeToString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(request.CodeVerifier)));
            if (challenge != flow.Challenge) { throw new HttpRequestException("invalid_grant", null, HttpStatusCode.BadRequest); }
            if (flow.Tokens is null) { return Task.FromResult<BrokerTokens?>(null); }
            _signIns.Remove(request.State);
            return Task.FromResult<BrokerTokens?>(flow.Tokens);
        }
    }
}
