using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal enum GitHubWriteScope
{
    IssuesWrite = 0,
    PullRequestsWrite = 1,
    ContentsWrite = 2,
}

internal sealed class GitHubInstallationTokens : IGitHubInstallationVerifier, IDisposable
{
    public const string HttpClientName = "IntoChat.OS.GitHub.Tokens";
    internal const int DefaultCapacity = 32;

    private readonly IEgress? _egress;
    private readonly HttpClient? _testHttp;
    private readonly bool _ownsHttp;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, Slot> _slots = new(StringComparer.Ordinal);
    private readonly GitHubAppRegistration _registration;
    private readonly int _capacity;

    [ActivatorUtilitiesConstructor]
    public GitHubInstallationTokens(GitHubAppRegistration registration, IEgress egress, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(egress);
        _registration = registration;
        _egress = egress;
        _capacity = DefaultCapacity;
        _time = time ?? TimeProvider.System;
    }

    public GitHubInstallationTokens(GitHubAppRegistration registration) : this(registration, (HttpMessageHandler?)null, null) { }

    internal GitHubInstallationTokens(GitHubAppRegistration registration, HttpMessageHandler? handler, TimeProvider? time, int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _registration = registration;
        _capacity = capacity;
        _ownsHttp = true;
        _testHttp = handler is null
            ? new HttpClient(CreateDefaultHandler(), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 65536 }
            : new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 65536 };
        _time = time ?? TimeProvider.System;
    }

    internal static HttpMessageHandler CreateDefaultHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(15),
    };

    internal int CachedConnections => _slots.Count;

    private HttpClient Client() => _testHttp ?? _egress!.Client(HttpClientName);

    public void Forget(string connectionKey)
    {
        if (_slots.TryRemove(connectionKey, out var slot)) { slot.Token = null; }
    }

    internal async Task<string> GetTokenAsync(GitHubRepository repository, bool refresh, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.Key);
        var slot = SlotFor(repository.Key);
        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!refresh && slot.Repository == repository && slot.Token is not null && slot.Expiry > _time.GetUtcNow().AddMinutes(2))
            {
                return slot.Token;
            }

            var permissions = GitHubInstallationTokenMint.ReadOnlyPermissions();
            var (token, expiry, granted) = await GitHubInstallationTokenMint.MintAsync(Client(), _registration, _time, repository, permissions, cancellationToken).ConfigureAwait(false);
            if (granted.EnumerateObject().Any(static permission => permission.Value.GetString() != "read"))
            {
                throw new GitHubAccessDeniedException("GitHub did not grant a read-only installation token.");
            }

            slot.Token = token;
            slot.Expiry = expiry;
            slot.Repository = repository;
            return token;
        }
        catch (Exception error) when (GitHubInstallationTokenMint.IsMintFailure(error))
        {
            throw new GitHubUnavailableException("GitHub App authentication could not be completed. Check the configured App key and connection.");
        }
        finally { slot.Gate.Release(); }
    }

    internal async Task<string> GetWriteTokenAsync(GitHubRepository repository, GitHubWriteScope scope, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.Key);
        var expectedPermission = ScopePermissionName(scope);
        var requested = GitHubInstallationTokenMint.WritePermissions(scope);
        try
        {
            var (token, _, granted) = await GitHubInstallationTokenMint.MintAsync(Client(), _registration, _time, repository, requested, cancellationToken).ConfigureAwait(false);
            ValidateWriteGrant(granted, expectedPermission);
            return token;
        }
        catch (Exception error) when (GitHubInstallationTokenMint.IsMintFailure(error))
        {
            throw new GitHubUnavailableException("GitHub App write authentication could not be completed. Check the configured App key and permissions.");
        }
    }

    private static void ValidateWriteGrant(JsonElement permissions, string expectedPermission)
    {
        var grantedWrite = false;
        foreach (var permission in permissions.EnumerateObject())
        {
            var level = permission.Value.GetString();
            if (string.Equals(permission.Name, expectedPermission, StringComparison.Ordinal))
            {
                grantedWrite = string.Equals(level, "write", StringComparison.Ordinal);
            }
            else if (!string.Equals(level, "read", StringComparison.Ordinal))
            {
                throw new GitHubAccessDeniedException($"GitHub granted unexpected '{permission.Name}: {level}' on a narrow '{expectedPermission}' installation token.");
            }
        }

        if (!grantedWrite)
        {
            throw new GitHubAccessDeniedException($"GitHub did not grant '{expectedPermission}: write' on the installation token.");
        }
    }

    internal static string ScopePermissionName(GitHubWriteScope scope) => scope switch
    {
        GitHubWriteScope.IssuesWrite => "issues",
        GitHubWriteScope.PullRequestsWrite => "pull_requests",
        GitHubWriteScope.ContentsWrite => "contents",
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown GitHub write scope."),
    };

    private Slot SlotFor(string key)
    {
        var now = _time.GetUtcNow();
        if (!_slots.ContainsKey(key) && _slots.Count >= _capacity)
        {
            foreach (var (stale, entry) in _slots)
            {
                if (entry.Token is null || entry.Expiry <= now) { _slots.TryRemove(stale, out _); }
            }

            while (_slots.Count >= _capacity && _slots.OrderBy(pair => pair.Value.LastUsed).Select(pair => pair.Key).FirstOrDefault() is { } oldest)
            {
                _slots.TryRemove(oldest, out _);
            }
        }

        var slot = _slots.GetOrAdd(key, static _ => new Slot());
        slot.LastUsed = now;
        return slot;
    }

    internal static string CreateAppJwt(GitHubAppCredentials app, DateTimeOffset now)
        => GitHubInstallationTokenMint.CreateAppJwt(app, now);

    public async Task VerifyAsync(GitHubRepository repository, CancellationToken ct)
    {
        var bearer = repository.IsDirectToken
            ? GitHubCredentialScope.RequirePersonalAccessToken(repository.Key)
            : await GetTokenAsync(repository, false, ct).ConfigureAwait(false);
        using var request = ConnectorHttp.Request(HttpMethod.Get, new Uri(repository.ApiHost, repository.RepositoryPath), bearer: bearer, accept: null, headers: GitHubInstallationTokenMint.ApplyHeaders);
        try
        {
            using var response = await Client().SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) { throw new GitHubAccessDeniedException("The connected GitHub repository could not be verified."); }
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
            ValidateRepositoryIdentity(document.RootElement, repository);
        }
        catch (Exception error) when (error is not GitHubAccessDeniedException && (error is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException))
        {
            throw new GitHubUnavailableException("The connected GitHub repository could not be verified.");
        }
    }

    private static void ValidateRepositoryIdentity(JsonElement repo, GitHubRepository repository)
    {
        if (repo.GetProperty("id").GetInt64() != repository.RepositoryId
            || !string.Equals(repo.GetProperty("name").GetString(), repository.Name, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(repo.GetProperty("owner").GetProperty("login").GetString(), repository.Owner, StringComparison.OrdinalIgnoreCase))
        {
            throw new GitHubAccessDeniedException("The repository was renamed or transferred. Reconnect GitHub.");
        }
    }

    internal static void AddHeaders(HttpRequestMessage request)
    {
        request.Headers.UserAgent.ParseAdd("IntoChatOS/1.0");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public void Dispose()
    {
        if (_ownsHttp) { _testHttp?.Dispose(); }
        foreach (var slot in _slots.Values)
        {
            slot.Token = null;
            slot.Gate.Dispose();
        }
        _slots.Clear();
    }

    private sealed class Slot
    {
        internal readonly SemaphoreSlim Gate = new(1);
        internal GitHubRepository? Repository;
        internal string? Token;
        internal DateTimeOffset Expiry;
        internal DateTimeOffset LastUsed;
    }
}
