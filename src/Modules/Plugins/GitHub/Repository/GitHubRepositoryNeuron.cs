using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Limits;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Integrations;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

// One repository connection, keyed {brain}/connection/github/{id}. Supports three auth modes:
// Fine-Grained PAT ("pat"), user OAuth token ("user-oauth" when no GitHub App is registered),
// and GitHub App installation tokens ("app").
[DigitalBrain.Neurons.Neuron("github", State = "github")]
internal sealed partial class GitHubRepositoryNeuron : ConnectionNeuron<GitHubRepositoryState>, IRepository, IGitHubInbound
{
    internal const int MaxProcessedDeliveries = 512;
    internal const int MaxPullRequests = GitHubObservationReducer.MaxPullRequests;
    internal const int MaxIssues = GitHubObservationReducer.MaxIssues;
    internal const int MaxDraftPreviews = 64;
    internal const int MaxProcessedCommentReceipts = 256;
    internal const string HookSecretName = "hook";
    private const string ValueSecretName = "value";
    internal const string GitHubMcpUrl = GitHubMcpSync.GitHubMcpUrl;
    internal const string GitHubMcpTitle = GitHubMcpSync.GitHubMcpTitle;
    internal const string GitHubMcpConnectionKey = GitHubMcpSync.GitHubMcpConnectionKey;
    private static readonly TimeSpan DraftPreviewLifetime = TimeSpan.FromMinutes(10);
    private const string RevokedDetail = "GitHub revoked access to the repository. Reconnect GitHub.";

    private readonly IGitHubRepositorySource _source;
    private readonly IGitHubUserAccess _access;
    private readonly IGitHubInstallationVerifier _verifier;
    private readonly GitHubAppRegistration _registration;

    public GitHubRepositoryNeuron(IGitHubRepositorySource source, IGitHubUserAccess access, IGitHubInstallationVerifier verifier,
        GitHubAppRegistration registration)
    {
        _source = source;
        _access = access;
        _verifier = verifier;
        _registration = registration;
    }

    private string NormalizedAuthKind => Snapshot.AuthKind?.ToLowerInvariant() switch
    {
        "pat" => "pat",
        "user-oauth" => "user-oauth",
        _ => "app",
    };
    private bool IsPatAuth => NormalizedAuthKind == "pat";
    private bool IsDirectAuth => NormalizedAuthKind is "pat" or "user-oauth";
    private GitHubRepository Repository => new(FullKey, Snapshot.AppId, Snapshot.InstallationId, Snapshot.RepositoryId, Snapshot.Owner, Snapshot.Name, NormalizedAuthKind);
    [DigitalBrain.Slot(Key = "default")]
    private partial DigitalBrain.Limits.IPolicies Policies { get; }
    private string RepositoryFact => $"{Snapshot.Owner}/{Snapshot.Name}";

    private GitHubTokenRefresher Refresher => ServiceProvider?.GetService(typeof(GitHubTokenRefresher)) as GitHubTokenRefresher
        ?? throw new InvalidOperationException("No GitHub token refresher is registered.");

    private IIntegrationCloudBroker? Broker => ServiceProvider?.GetService(typeof(IIntegrationCloudBroker)) as IIntegrationCloudBroker;

    protected override async Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant)
    {
        if (IsPersonalAccessTokenGrant(grant))
        {
            await ApplyDirectAuthAsync("pat", grant.AccessToken, grant.Target, responseMetadata: grant.Response).ConfigureAwait(true);
            // ConnectionNeuron seals accepted.AccessToken into State.Secrets["access"]; plaintext never touches GitHubRepositoryState.
            // A PAT neither expires on a schedule nor refreshes.
            return grant with { RefreshToken = null, ExpiresAt = null };
        }

        var appId = IsUserOAuthGrant(grant)
            ? null
            : await _registration.ReadAppIdAsync(CancellationToken.None).ConfigureAwait(true);

        if (appId is null)
        {
            await ApplyDirectAuthAsync("user-oauth", grant.AccessToken, grant.Target, responseMetadata: grant.Response).ConfigureAwait(true);
            // A user token (gho_/ghu_) is sealed into State.Secrets["access"] and used directly as the Bearer token. A GitHub App
            // user token expires after eight hours; its refresh token is sealed too, and UseCredentialAsync refreshes ahead.
            return grant;
        }

        var target = grant.Target ?? throw new GitHubUnavailableException("Choose one GitHub repository.");
        var resolved = (await _access.ResolveAsync(grant.AccessToken, appId.Value, target, CancellationToken.None).ConfigureAwait(true)) with { Key = FullKey, AuthKind = "app" };
        await _verifier.VerifyAsync(resolved, CancellationToken.None).ConfigureAwait(true);
        await GitHubRepositoryIndexCoordinator.RemoveStaleAsync(
            ServiceProvider,
            FullKey,
            Snapshot.InstallationId,
            Snapshot.RepositoryId,
            resolved.InstallationId,
            resolved.RepositoryId).ConfigureAwait(true);
        await SaveQuietly(BuildConnectedState(resolved, "app")).ConfigureAwait(true);
        // The user token proved access once; installation tokens do the ongoing work.
        return grant with { AccessToken = "installation", RefreshToken = null, ExpiresAt = null };
    }

    private async Task ApplyDirectAuthAsync(
        string authKind,
        string token,
        string? explicitTarget,
        string? responseMetadata = null,
        bool sealTokenAsValueSecret = false)
    {
        var effectiveTarget = explicitTarget
            ?? TryExtractTargetFromResponse(responseMetadata)
            ?? ExistingOrDerivedTarget()
            ?? throw new GitHubUnavailableException("Choose one GitHub repository.");

        var resolved = (await _access.ResolvePersonalAccessTokenAsync(token, effectiveTarget, CancellationToken.None).ConfigureAwait(true))
            with
        { Key = FullKey, AuthKind = authKind };
        using (GitHubCredentialScope.UsePersonalAccessToken(FullKey, token))
        {
            await _verifier.VerifyAsync(resolved, CancellationToken.None).ConfigureAwait(true);
        }

        await GitHubRepositoryIndexCoordinator.RemoveStaleAsync(
            ServiceProvider,
            FullKey,
            Snapshot.InstallationId,
            Snapshot.RepositoryId,
            nextInstallationId: 0,
            nextRepositoryId: resolved.RepositoryId).ConfigureAwait(true);

        Dictionary<string, SealedSecret>? updatedSecrets = null;
        if (sealTokenAsValueSecret)
        {
            updatedSecrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal)
            {
                [ValueSecretName] = await SealSecretAsync(ValueSecretName, token).ConfigureAwait(true),
            };
        }

        await SaveQuietly(BuildConnectedState(resolved, authKind, updatedSecrets)).ConfigureAwait(true);
    }

    private GitHubRepositoryState BuildConnectedState(
        GitHubRepository resolved,
        string authKind,
        Dictionary<string, SealedSecret>? updatedSecrets = null)
    {
        var isApp = string.Equals(authKind, "app", StringComparison.Ordinal);
        var baseState = Snapshot.RepositoryId != resolved.RepositoryId
            ? Snapshot with { PullRequests = [], Issues = [], DraftPreviews = [], ProcessedCommentReceipts = [], LastWebhookAt = null }
            : Snapshot;
        var next = baseState with
        {
            AuthKind = authKind,
            AppId = isApp ? resolved.AppId : 0,
            InstallationId = isApp ? resolved.InstallationId : 0,
            RepositoryId = resolved.RepositoryId,
            Owner = resolved.Owner,
            Name = resolved.Name,
            Account = $"{resolved.Owner}/{resolved.Name}",
        };
        return updatedSecrets is not null ? next with { Secrets = updatedSecrets } : next;
    }

    protected override async Task OnConnectedAsync()
    {
        if (string.Equals(Snapshot.AuthMethodId, "pat", StringComparison.OrdinalIgnoreCase)
            && Snapshot.Secrets.ContainsKey(ValueSecretName))
        {
            await FinalizeDirectPatConnectAsync().ConfigureAwait(true);
        }

        await GitHubRepositoryIndexCoordinator.RegisterConnectedAsync(
            ServiceProvider,
            FullKey,
            Snapshot.InstallationId,
            Snapshot.RepositoryId,
            IsDirectAuth).ConfigureAwait(true);

        if (IsDirectAuth)
        {
            await GitHubMcpSync.SyncAsync(Id.Brain, FullKey, UseCredentialAsync, Get<IConnection>, GetLogger()).ConfigureAwait(true);
        }

        await RefreshHookAsync(force: true).ConfigureAwait(true);
    }

    // A refreshed user token re-binds the GitHub MCP connection, so it never holds the bearer that just lapsed.
    protected override Task OnCredentialRotatedAsync()
        => IsDirectAuth
            ? GitHubMcpSync.SyncAsync(Id.Brain, FullKey, UseCredentialAsync, Get<IConnection>, GetLogger())
            : Task.CompletedTask;

    protected override async Task OnDisconnectedAsync()
    {
        _verifier.Forget(FullKey);

        await GitHubRepositoryIndexCoordinator.UnregisterDisconnectedAsync(
            ServiceProvider,
            FullKey,
            Snapshot.InstallationId,
            Snapshot.RepositoryId).ConfigureAwait(true);

        await GitHubMcpSync.DisconnectIfLastAsync(
            Id.Brain,
            Key.Brain,
            Key.Connection,
            FullKey,
            Context.Get<DigitalBrain.Capabilities.Connections.Catalog.IConnectionCatalog>,
            Get<IConnection>,
            GetLogger()).ConfigureAwait(true);

        await RemoveHookAsync().ConfigureAwait(true);
    }

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        try
        {
            using var scope = IsDirectAuth ? GitHubCredentialScope.UsePersonalAccessToken(FullKey, credential.Value) : null;
            await _verifier.VerifyAsync(Repository, ct);
            return ConnectionProbeResult.Connected();
        }
        catch (GitHubAccessDeniedException error) { return ConnectionProbeResult.Failing(error.Message); }
    }

    // Installation tokens are minted per call and PATs do not expire, so only a user token (device or OAuth sign-in) refreshes.
    protected override Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
        => credential.Refresh is { } refresh && IsDirectAuth && !IsPatAuth
            ? Refresher.RefreshAsync(Key.Brain, Snapshot.AuthMethodId, refresh, ct)
            : throw new InvalidOperationException("Only a GitHub user token refreshes.");

    // The inbound face: only the kernel or the GitHub module acting as itself revokes.
    public async Task Revoke(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Context.Caller?.Actor is not (Actor.Kernel or Actor.Module { Id: GitHubModule.ManifestName }))
        { throw new UnauthorizedAccessException($"Only the platform can revoke connection github/{Key.Connection}."); }
        await RevokeAsync(reason);
    }

    [global::Orleans.Concurrency.ReadOnly]
    public Task<GitHubRepository?> Coordinates()
    {
        RequireOwnBrain();
        return Task.FromResult(Snapshot.Status == ConnectionStatus.Connected ? Repository : null);
    }

    // A registered App's deliveries arrive unstamped once the App's secret proved them; the neuron acts only on a delivery whose
    // routing hints name its own installation and repository.
    public async Task<bool> AcceptRepositoryEvent(RepositoryEvent receipt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.DeliveryId);
        RequireOwnBrain();
        RequireModule("delivers a GitHub event to");
        if (Snapshot.Status != ConnectionStatus.Connected) { return false; }
        if ((!IsDirectAuth && receipt.Installation != Snapshot.InstallationId)
            || receipt.Repository is { } repository && repository != Snapshot.RepositoryId
            || (IsDirectAuth && receipt.Repository is null && receipt.Event != "ping")
            || (!IsDirectAuth && receipt.App is { } app && app != Snapshot.AppId))
        { throw new UnauthorizedAccessException($"The delivery does not address connection github/{Key.Connection}."); }
        if (Snapshot.ProcessedDeliveries.Contains(receipt.DeliveryId, StringComparer.Ordinal)) { return false; }

        var deliveries = Snapshot.ProcessedDeliveries.Append(receipt.DeliveryId).TakeLast(MaxProcessedDeliveries).ToArray();
        if (receipt.Action == "revoked")
        {
            await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = Context.Time.GetUtcNow() });
            await RevokeAsync(RevokedDetail);
            return true;
        }

        try
        {
            await ApplyAsync(receipt.Number, receipt, deliveries, Context.Time.GetUtcNow(), cancellationToken);
        }
        catch (GitHubAccessDeniedException error)
        {
            // A denied installation token or vanished repository fails this connection only; the
            // delivery is recorded so a redelivery does not retry it. The message is a fixed sentence.
            await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries });
            await MarkFailing(error.Message);
        }
        return true;
    }

    // A delivery to this connection's hook. Signed: it must hold under the connection's own secret. Forwarded: the hooks route
    // verified IntoChat Cloud's assertion for this brain. Either way it is classified for these coordinates and deduped by id.
    public async Task<WebhookOutcome> AcceptHook(GitHubHookDelivery delivery, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        RequireOwnBrain();
        // Forwarded deliveries skip the HMAC (the hooks route verified the cloud's assertion), so only the GitHub module acting as
        // itself, or the kernel, may hand one in: an app, agent or person of the brain cannot inject events or a revocation.
        RequireModule("delivers a webhook to");
        var lifecycle = delivery.Forwarded && delivery.Event == "installation";
        if (Snapshot.Status != ConnectionStatus.Connected && !lifecycle) { return WebhookOutcome.Unknown; }
        if (!delivery.Forwarded)
        {
            if (!string.Equals(delivery.Hook, Snapshot.HookId, StringComparison.Ordinal)
                || !Snapshot.Secrets.TryGetValue(HookSecretName, out var sealedSecret))
            {
                return WebhookOutcome.Unknown;
            }

            var secret = await OpenSecretAsync(sealedSecret).ConfigureAwait(true);
            if (!WebhookSignature.Holds(WebhookScheme.GitHub, delivery.Signature, delivery.Body, WebhookSignature.SecretBytes(secret)))
            {
                return WebhookOutcome.Refused;
            }
        }

        if (Snapshot.ProcessedDeliveries.Contains(delivery.DeliveryId, StringComparer.Ordinal)) { return WebhookOutcome.Duplicate; }
        JsonDocument document;
        try { document = JsonDocument.Parse(delivery.Body, new JsonDocumentOptions { MaxDepth = 32 }); }
        catch (JsonException) { return WebhookOutcome.BadRequest; }
        using (document)
        {
            var payload = document.RootElement;
            if (delivery.Forwarded && delivery.Event == "installation")
            {
                return await AcceptInstallationLifecycleAsync(delivery.DeliveryId, payload).ConfigureAwait(true);
            }

            if (GitHubHookReceiver.RejectCheckPayloadWithInvalidHeadSha(payload, delivery.Event)) { return WebhookOutcome.BadRequest; }
            var classification = GitHubWebhookHandler.Classify(Repository, payload, delivery.Event);
            if (classification.Failure is { } failure) { return failure; }
            var receipt = GitHubWebhookHandler.ToEvent(delivery.DeliveryId, classification, payload,
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(delivery.Body)),
                GitHubWebhookHandler.Number(payload, "installation", "id"), GitHubWebhookHandler.Number(payload, "repository", "id"), app: null);
            try
            {
                return await AcceptRepositoryEvent(receipt, cancellationToken).ConfigureAwait(true) ? WebhookOutcome.Accepted : WebhookOutcome.Duplicate;
            }
            catch (UnauthorizedAccessException) { return WebhookOutcome.Refused; }
        }
    }

    // The shared App's installation was deleted, suspended or unsuspended (forwarded by the cloud, its body narrowed to this
    // brain's repositories). Only a connection whose hook the cloud routes for that installation acts: deleted or suspended
    // revokes it; unsuspended is recorded, and a probe then finds access restored.
    private async Task<WebhookOutcome> AcceptInstallationLifecycleAsync(string deliveryId, JsonElement payload)
    {
        if (Snapshot.BrokerInstallationId is not { } installation || GitHubWebhookHandler.Number(payload, "installation", "id") != installation)
        {
            return WebhookOutcome.Ignored;
        }

        var deliveries = Snapshot.ProcessedDeliveries.Append(deliveryId).TakeLast(MaxProcessedDeliveries).ToArray();
        switch (GitHubWebhookHandler.String(payload, "action"))
        {
            case "deleted" or "suspend":
                await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = Context.Time.GetUtcNow() }).ConfigureAwait(true);
                await RevokeAsync(RevokedDetail).ConfigureAwait(true);
                return WebhookOutcome.Accepted;
            case "unsuspend":
                // Access is back; the person's next probe (or the next start's refresh) reconnects the connection.
                await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = Context.Time.GetUtcNow() }).ConfigureAwait(true);
                return WebhookOutcome.Accepted;
            default:
                return WebhookOutcome.Ignored;
        }
    }

    public Task RefreshHook(bool force)
    {
        RequireModule("refreshes the hook of");
        return RefreshHookAsync(force);
    }

    private void RequireModule(string act)
    {
        if (Context.Caller?.Actor is not (Actor.Kernel or Actor.Module { Id: GitHubModule.ManifestName }))
        { throw new UnauthorizedAccessException($"Only the platform {act} connection github/{Key.Connection}."); }
    }

    public async Task<RepositoryView> Refresh(RefreshRepository request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireAvailable();
        if (request.Number is { } number)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        }

        await ApplyAsync(request.Number, trigger: null, Snapshot.ProcessedDeliveries, webhookAt: null, CancellationToken.None);
        return View();
    }

    // IConnection.Read is the base's; this is the repository face's own view.
    Task<RepositoryView> IRepository.Read() => Task.FromResult(View());

    public Task<PullRequestsRead> ReadPullRequests()
    {
        RequireAvailable();
        return Task.FromResult(new PullRequestsRead(Snapshot.PullRequests, true));
    }

    public async Task<PullRequestRead> ReadPullRequest(ReadPullRequest query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        RequireAvailable();
        var snapshot = await ExecuteWithAuthAsync((repo, ct) => _source.GetPullRequestAsync(repo, query.Number, ct), cancellationToken).ConfigureAwait(true);
        return new(snapshot);
    }

    public async Task<ReviewEvidenceRead> ReadReviewEvidence(ReadReviewEvidence query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        RequireAvailable();
        return await ExecuteWithAuthAsync(async (repository, ct) =>
        {
            var current = await _source.GetPullRequestAsync(repository, query.Expected.Number, ct).ConfigureAwait(true);
            if (current.Revision != query.Expected.Revision || current.CiRevision != query.Expected.CiRevision)
            {
                return new ReviewEvidenceRead(current, null, "The PR or CI changed; use the current revision.");
            }

            var data = await _source.GetReviewEvidenceAsync(repository, current, ct).ConfigureAwait(true);
            var confirmation = await _source.GetPullRequestAsync(repository, current.Number, ct).ConfigureAwait(true);
            return confirmation.Revision == current.Revision && confirmation.CiRevision == current.CiRevision && data.Complete
                ? new ReviewEvidenceRead(confirmation, data)
                : new ReviewEvidenceRead(confirmation, null, "The evidence changed during retrieval or was incomplete.");
        }, cancellationToken).ConfigureAwait(true);
    }

    public Task<RequiredChecksRead> ReadRequiredChecks(CancellationToken cancellationToken = default)
    {
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, ct) => _source.GetRequiredChecksAsync(repo, null, ct), cancellationToken);
    }

    public Task<IssuesRead> ReadIssues()
    {
        RequireAvailable();
        return Task.FromResult(new IssuesRead(Snapshot.Issues, true));
    }

    public async Task<IssueRead> ReadIssue(ReadIssue query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(query.Number, 1);
        RequireAvailable();
        var rawSnapshot = await ExecuteWithAuthAsync((repo, ct) => _source.GetIssueAsync(repo, query.Number, ct), cancellationToken).ConfigureAwait(true);
        var fencedBody = IssueRead.FenceUntrustedBody(Snapshot.Owner, Snapshot.Name, Snapshot.RepositoryId, rawSnapshot);
        return new IssueRead(rawSnapshot with { Body = fencedBody }, fencedBody);
    }

    public Task<IssueCommentPreview[]> ReadPendingIssueDrafts()
    {
        if (Snapshot.Status != ConnectionStatus.Connected)
        {
            return Task.FromResult<IssueCommentPreview[]>([]);
        }

        var now = Context.Time.GetUtcNow();
        var pending = Snapshot.DraftPreviews.Where(draft => draft.ExpiresAt > now).ToArray();
        return Task.FromResult(pending);
    }

    public async Task<bool> DismissIssueDraft(string previewId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireAvailable();
        if (string.IsNullOrWhiteSpace(previewId))
        {
            return false;
        }

        var normalizedId = previewId.Trim();
        var nextPreviews = Snapshot.DraftPreviews
            .Where(draft => !string.Equals(draft.PreviewId, normalizedId, StringComparison.Ordinal))
            .ToArray();
        if (nextPreviews.Length == Snapshot.DraftPreviews.Length)
        {
            return false;
        }

        await SaveQuietly(Snapshot with { DraftPreviews = nextPreviews });
        return true;
    }

    public async Task<IssueCommentPreview> PreviewIssueComment(PreviewIssueCommentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.IssueNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Body);
        cancellationToken.ThrowIfCancellationRequested();
        RequireAvailable();

        var now = Context.Time.GetUtcNow();
        var retained = Snapshot.DraftPreviews
            .Where(draft => draft.ExpiresAt > now)
            .OrderBy(static draft => draft.CreatedAt ?? DateTimeOffset.MinValue)
            .TakeLast(MaxDraftPreviews - 1)
            .ToArray();
        var normalizedLabels = NormalizeLabels(request.SuggestedLabels);
        var preview = new IssueCommentPreview(
            PreviewId: Guid.NewGuid().ToString("N"),
            IssueNumber: request.IssueNumber,
            Body: request.Body.Trim(),
            SuggestedLabels: normalizedLabels,
            ExpiresAt: now.Add(DraftPreviewLifetime),
            Repository: RepositoryFact,
            CreatedAt: now);

        await SaveQuietly(Snapshot with { DraftPreviews = [.. retained, preview] });
        // A stored reply draft waits for a person: Ino tells them, and posts or dismisses it when they say so.
        var known = Snapshot.Issues.FirstOrDefault(issue => issue.Number == request.IssueNumber);
        await PublishAsync(new IssueReplyDrafted(
            request.IssueNumber,
            preview.PreviewId,
            string.Create(CultureInfo.InvariantCulture, $"github:{Snapshot.RepositoryId}:issue:{request.IssueNumber}"),
            RepositoryFact,
            known?.Title ?? "",
            known?.Url ?? ""));
        return preview;
    }

    public async Task<IssueCommentResult> CommentOnIssue(CommentOnIssueRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RequireAvailable();

        var now = Context.Time.GetUtcNow();
        var hasPreview = !string.IsNullOrWhiteSpace(request.PreviewId);
        var effectiveRequestId = !string.IsNullOrWhiteSpace(request.RequestId)
            ? request.RequestId.Trim()
            : hasPreview
                ? $"preview:{request.PreviewId!.Trim()}"
                : Guid.NewGuid().ToString("N");

        if (!string.IsNullOrWhiteSpace(request.RequestId) || hasPreview)
        {
            var existingReceipt = Snapshot.ProcessedCommentReceipts.FirstOrDefault(receipt =>
                string.Equals(receipt.RequestId, effectiveRequestId, StringComparison.Ordinal)
                && (request.IssueNumber <= 0 || receipt.IssueNumber == request.IssueNumber));
            if (existingReceipt is not null)
            {
                return new IssueCommentResult(
                    existingReceipt.IssueNumber,
                    existingReceipt.CommentId,
                    existingReceipt.CommentUrl,
                    existingReceipt.AppliedLabels,
                    existingReceipt.RequestId,
                    Deduplicated: true);
            }
        }

        int effectiveIssueNumber;
        string effectiveBody;
        string[] effectiveLabels;
        string? consumedPreviewId = null;

        if (hasPreview)
        {
            var previewId = request.PreviewId!.Trim();
            var preview = Snapshot.DraftPreviews.FirstOrDefault(candidate => string.Equals(candidate.PreviewId, previewId, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"Issue comment preview '{previewId}' was not found.");
            if (preview.ExpiresAt <= now)
            {
                throw new InvalidOperationException($"Issue comment preview '{previewId}' has expired.");
            }
            if (request.IssueNumber > 0 && request.IssueNumber != preview.IssueNumber)
            {
                throw new InvalidOperationException($"Issue comment preview '{previewId}' belongs to issue #{preview.IssueNumber}, not #{request.IssueNumber}.");
            }

            effectiveIssueNumber = preview.IssueNumber;
            effectiveBody = !string.IsNullOrWhiteSpace(request.Body) ? request.Body.Trim() : preview.Body;
            effectiveLabels = request.Labels is not null ? NormalizeLabels(request.Labels) : preview.SuggestedLabels;
            consumedPreviewId = previewId;
        }
        else
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(request.IssueNumber, 1);
            ArgumentException.ThrowIfNullOrWhiteSpace(request.Body);
            effectiveIssueNumber = request.IssueNumber;
            effectiveBody = request.Body.Trim();
            effectiveLabels = NormalizeLabels(request.Labels);
        }

        var commentFacts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = effectiveIssueNumber.ToString(CultureInfo.InvariantCulture),
        };

        var posted = await ExecuteIssueWriteAsync((repository, outerCt) =>
            Policies.Guard("github.issue.comment", 1m, commentFacts, async ct =>
            {
                if (effectiveLabels.Length > 0)
                {
                    var labelFacts = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Repository"] = RepositoryFact,
                        ["Number"] = effectiveIssueNumber.ToString(CultureInfo.InvariantCulture),
                        ["Labels"] = string.Join(",", effectiveLabels),
                    };
                    return await Policies.Guard(
                        "github.issue.label",
                        1m,
                        labelFacts,
                        labelCt => _source.CommentOnIssueAsync(repository, effectiveIssueNumber, effectiveBody, effectiveLabels, effectiveRequestId, labelCt),
                        ct).ConfigureAwait(true);
                }

                return await _source.CommentOnIssueAsync(repository, effectiveIssueNumber, effectiveBody, effectiveLabels, effectiveRequestId, ct).ConfigureAwait(true);
            }, outerCt), cancellationToken).ConfigureAwait(true);

        var receiptEntry = new IssueCommentReceipt(
            posted.IssueNumber,
            effectiveRequestId,
            posted.CommentId,
            posted.CommentUrl,
            posted.AppliedLabels,
            now);
        var nextPreviews = Snapshot.DraftPreviews
            .Where(draft => draft.ExpiresAt > now && (consumedPreviewId is null || !string.Equals(draft.PreviewId, consumedPreviewId, StringComparison.Ordinal)))
            .ToArray();
        var nextReceipts = Snapshot.ProcessedCommentReceipts
            .Append(receiptEntry)
            .TakeLast(MaxProcessedCommentReceipts)
            .ToArray();
        await SaveQuietly(Snapshot with
        {
            DraftPreviews = nextPreviews,
            ProcessedCommentReceipts = nextReceipts,
        });

        return posted;
    }

    public async Task<IssueCreated> CreateIssue(CreateIssueRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        cancellationToken.ThrowIfCancellationRequested();
        RequireAvailable();

        var facts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Title"] = request.Title.Trim(),
        };

        return await ExecuteIssueWriteAsync((repository, outerCt) =>
            Policies.Guard(
                "github.issue.create",
                1m,
                facts,
                ct => _source.CreateIssueAsync(repository, request, ct),
                outerCt),
            cancellationToken).ConfigureAwait(true);
    }

    public async Task PushBranch(PushBranchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireAvailable();
        // GitHub reports acceptance in the response, so Guard's "a throw is not dispatched" reading holds for every write here.
        await ExecuteWithAuthAsync((repository, outerCt) => Policies.Guard("github.branch.push", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Branch"] = request.Branch,
        }, ct => _source.PushBranchAsync(repository, request, ct), outerCt), CancellationToken.None).ConfigureAwait(true);
    }

    public async Task<PullRequestView> CreatePullRequest(CreatePullRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireAvailable();
        return await ExecuteWithAuthAsync((repository, outerCt) => Policies.Guard("github.pull-request.create", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Branch"] = request.HeadBranch,
        }, ct => _source.CreatePullRequestAsync(repository, request, ct), outerCt), CancellationToken.None).ConfigureAwait(true);
    }

    public async Task ReplyToReviewComment(ReplyReviewComment request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireAvailable();
        await ExecuteWithAuthAsync((repository, outerCt) => Policies.Guard("github.review.reply", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = request.PullRequestNumber.ToString(CultureInfo.InvariantCulture),
        }, ct => _source.ReplyToReviewCommentAsync(repository, request, ct), outerCt), CancellationToken.None).ConfigureAwait(true);
    }

    public async Task<ReviewSubmitted> SubmitReview(SubmitReviewRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Number, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.HeadSha);
        ct.ThrowIfCancellationRequested();
        RequireAvailable();

        return await ExecuteWithAuthAsync((repository, outerCt) => Policies.Guard("github.review.submit", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = request.Number.ToString(CultureInfo.InvariantCulture),
            ["Verdict"] = request.Verdict.ToString(),
        }, guardCt => _source.SubmitReviewAsync(repository, request, guardCt), outerCt), ct).ConfigureAwait(true);
    }

    public async Task MergePullRequest(MergePullRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireAvailable();
        RequireMergeProvenance();

        await ExecuteWithAuthAsync(async (repository, outerCt) =>
        {
            var current = await _source.GetPullRequestAsync(repository, request.PullRequestNumber, outerCt).ConfigureAwait(true);
            if (!string.Equals(current.HeadSha, request.ExpectedHeadSha, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Remote branch HEAD SHA '{current.HeadSha}' does not match expected HEAD SHA '{request.ExpectedHeadSha}'.");
            }

            await Policies.Guard("github.pull-request.merge", 1m, new Dictionary<string, string>
            {
                ["Repository"] = RepositoryFact,
                ["Number"] = request.PullRequestNumber.ToString(CultureInfo.InvariantCulture),
            }, ct => _source.MergePullRequestAsync(repository, request, ct), outerCt).ConfigureAwait(true);
        }, CancellationToken.None).ConfigureAwait(true);
    }

    private void RequireMergeProvenance()
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException("Caller is not authenticated or stamped.");

        if (caller.Actor is Actor.Person or Actor.Kernel)
        {
            return;
        }

        throw new UnauthorizedAccessException($"Caller {caller.Actor.GetType().Name} (for {CallerRules.ActsFor(caller)}) is not authorized to merge pull requests on github/{Key.Connection}.");
    }

    // The index entry stays: Coordinates() and AcceptRepositoryEvent skip a connection that is not
    // Connected, and a probe that finds access restored brings its webhooks back with it.
    private Task RevokeAsync(string reason)
    {
        _verifier.Forget(FullKey);
        return MarkFailing(reason);
    }

    // One-shot reconcile of open issues and pull requests after a start, a reconnect or a new hook: what any missed delivery
    // would have changed. It runs once per catch-up, never on a timer.
    internal async Task ReconcileOnceAsync(CancellationToken cancellationToken)
    {
        if (Snapshot.Status != ConnectionStatus.Connected || Snapshot.RepositoryId <= 0)
        {
            return;
        }

        try
        {
            await ReconcileIssuesAsync(cancellationToken).ConfigureAwait(true);
            await ReconcilePullRequestsAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogWarning(error, "GitHub catch-up reconcile failed for {ConnectionKey}.", FullKey);
        }
    }

    private async Task ReconcileIssuesAsync(CancellationToken cancellationToken)
    {
        var result = await ExecuteWithAuthAsync(
            (repo, ct) => _source.ListOpenIssuesConditionalAsync(repo, null, ct),
            cancellationToken).ConfigureAwait(true);
        if (result.NotModified) { return; }
        var reduced = GitHubObservationReducer.ReconcilePolledIssues(
            Snapshot.Issues,
            result.Items,
            Snapshot.RepositoryId,
            Snapshot.Owner,
            Snapshot.Name);
        if (!reduced.Changed)
        {
            return;
        }

        await SaveQuietly(Snapshot with { Issues = reduced.Issues }).ConfigureAwait(true);

        foreach (var signal in reduced.Signals)
        {
            await PublishAsync(signal).ConfigureAwait(true);
        }
    }

    private async Task ReconcilePullRequestsAsync(CancellationToken cancellationToken)
    {
        var result = await ExecuteWithAuthAsync(
            (repo, ct) => _source.ListOpenPullRequestsConditionalAsync(repo, null, ct),
            cancellationToken).ConfigureAwait(true);
        if (result.NotModified) { return; }
        var reduced = GitHubObservationReducer.ReconcilePullRequests(
            Snapshot.PullRequests,
            result.Items,
            Snapshot.RepositoryId,
            repository: RepositoryFact);
        if (reduced.FailureReason is not null)
        {
            await MarkFailing(reduced.FailureReason).ConfigureAwait(true);
            return;
        }

        if (!reduced.Changed)
        {
            return;
        }

        await SaveQuietly(Snapshot with { PullRequests = reduced.PullRequests }).ConfigureAwait(true);

        foreach (var fact in reduced.Signals)
        {
            await PublishAsync(fact).ConfigureAwait(true);
        }
    }

    private async Task ApplyAsync(int? number, RepositoryEvent? trigger, string[] deliveries, DateTimeOffset? webhookAt, CancellationToken cancellationToken)
    {
        if (trigger?.Event is "issues" or "issue_comment")
        {
            await ApplyIssueEventAsync(trigger, deliveries, webhookAt, cancellationToken).ConfigureAwait(true);
            return;
        }

        IReadOnlyList<PullRequestSnapshot> fetched = [];
        if (trigger?.Event != "ping")
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(90));
            fetched = await RefreshAsync(number, deadline.Token).ConfigureAwait(true);
        }

        var reduced = GitHubObservationReducer.ReconcilePullRequests(
            Snapshot.PullRequests,
            fetched,
            Snapshot.RepositoryId,
            trigger,
            repository: RepositoryFact);
        if (reduced.FailureReason is not null)
        {
            await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries }).ConfigureAwait(true);
            await MarkFailing(reduced.FailureReason).ConfigureAwait(true);
            return;
        }

        await SaveQuietly(Snapshot with
        {
            PullRequests = reduced.PullRequests,
            ProcessedDeliveries = deliveries,
            LastWebhookAt = webhookAt ?? Snapshot.LastWebhookAt,
        }).ConfigureAwait(true);
        foreach (var fact in reduced.Signals)
        {
            await PublishAsync(fact).ConfigureAwait(true);
        }
    }

    private async Task ApplyIssueEventAsync(RepositoryEvent trigger, string[] deliveries, DateTimeOffset? webhookAt, CancellationToken cancellationToken)
    {
        if (trigger.Number is not { } issueNumber || issueNumber <= 0)
        {
            await SaveQuietly(Snapshot with
            {
                ProcessedDeliveries = deliveries,
                LastWebhookAt = webhookAt ?? Snapshot.LastWebhookAt,
            }).ConfigureAwait(true);
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var issue = await ExecuteWithAuthAsync((repo, ct) => _source.GetIssueAsync(repo, issueNumber, ct), deadline.Token).ConfigureAwait(true);
        var reduced = GitHubObservationReducer.ApplyIssueEvent(Snapshot.Issues, issue, trigger, Snapshot.RepositoryId, repository: RepositoryFact);
        if (reduced.FailureReason is not null)
        {
            await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries }).ConfigureAwait(true);
            await MarkFailing(reduced.FailureReason).ConfigureAwait(true);
            return;
        }

        await SaveQuietly(Snapshot with
        {
            Issues = reduced.Issues,
            ProcessedDeliveries = deliveries,
            LastWebhookAt = webhookAt ?? Snapshot.LastWebhookAt,
        }).ConfigureAwait(true);

        foreach (var signal in reduced.Signals)
        {
            await PublishAsync(signal).ConfigureAwait(true);
        }
    }

    private Task<IReadOnlyList<PullRequestSnapshot>> RefreshAsync(int? number, CancellationToken token)
        => ExecuteWithAuthAsync(async (repository, ct) =>
        {
            if (number is { } selected)
            {
                return (IReadOnlyList<PullRequestSnapshot>)[await _source.GetPullRequestAsync(repository, selected, ct).ConfigureAwait(true)];
            }

            var open = await _source.ListOpenPullRequestsAsync(repository, ct).ConfigureAwait(true);
            var all = open.ToList();
            foreach (var old in Snapshot.PullRequests.Where(item => item.IsOpen && !open.Any(current => current.Number == item.Number)))
            {
                all.Add(await _source.GetPullRequestAsync(repository, old.Number, ct).ConfigureAwait(true));
            }

            return all;
        }, token);

    private Task<T> ExecuteWithAuthAsync<T>(Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        var repository = Repository;
        if (!repository.IsDirectToken)
        {
            return action(repository, ct);
        }

        return UseCredentialAsync(async (credential, token) =>
        {
            using var scope = GitHubCredentialScope.UsePersonalAccessToken(repository.Key, credential.Value);
            return await action(repository, token).ConfigureAwait(true);
        }, ct);
    }

    private Task ExecuteWithAuthAsync(Func<GitHubRepository, CancellationToken, Task> action, CancellationToken ct)
        => ExecuteWithAuthAsync<bool>(async (repo, token) =>
        {
            await action(repo, token).ConfigureAwait(true);
            return true;
        }, ct);

    private async Task FinalizeDirectPatConnectAsync()
    {
        try
        {
            await UseCredentialAsync<bool>(async (credential, _) =>
            {
                var (token, target, _) = ParseDirectConnectPayload(credential.Value);
                await ApplyDirectAuthAsync(
                    "pat",
                    token,
                    target,
                    sealTokenAsValueSecret: true).ConfigureAwait(true);
                return true;
            }, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Roll back cleanly so a failed direct PAT connect never leaves Status=Connected
            // or raw unparsed JSON/pipe payload sealed in State.Secrets["value"].
            await SaveQuietly(Snapshot with
            {
                Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal),
            }).ConfigureAwait(true);
            await MarkFailing(error.Message).ConfigureAwait(true);
            throw;
        }
    }

    private IGitHubHookApi Hooks => ServiceProvider?.GetService(typeof(IGitHubHookApi)) as IGitHubHookApi
        ?? throw new InvalidOperationException("No GitHub hook API is registered.");

    // Keeps a direct-token connection's hook registered under the kernel's public URL, then catches up once on what it missed.
    // With an App user token on a desktop linked to IntoChat Cloud, the cloud's route table forwards the shared App's deliveries
    // for the installation to the hook (the token proves the person reaches the repository and is not kept there); otherwise the
    // connection creates a repository webhook with its own secret. An App-mode connection is covered by the App's own webhook
    // (/hooks/github/app) and only catches up.
    private async Task RefreshHookAsync(bool force)
    {
        if (Snapshot.Status != ConnectionStatus.Connected || Snapshot.RepositoryId <= 0) { return; }
        try
        {
            if (IsDirectAuth && ServiceProvider?.GetService(typeof(PublicIngress)) is PublicIngress ingress)
            {
                await EnsureHookIdAsync().ConfigureAwait(true);
                ingress.Demand();
                if (ingress.BaseUrl is { } baseUrl)
                {
                    var url = WebhookRoutes.UrlFor(baseUrl, GitHubModule.ManifestName, Snapshot.HookId!);
                    if (force || !string.Equals(Snapshot.HookUrl, url.AbsoluteUri, StringComparison.Ordinal))
                    {
                        await RegisterHookAsync(url).ConfigureAwait(true);
                    }
                }
            }

            await CatchUpAsync().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogWarning(error, "Refreshing the hook of {ConnectionKey} failed; the next start or URL change tries again.", FullKey);
        }
    }

    private async Task EnsureHookIdAsync()
    {
        if (Snapshot.HookId is { Length: > 0 } && Snapshot.Secrets.ContainsKey(HookSecretName)) { return; }
        var hook = WebhookRoutes.NewHook();
        var secrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal)
        {
            [HookSecretName] = await SealSecretAsync(HookSecretName, WebhookRoutes.NewSecret()).ConfigureAwait(true),
        };
        await SaveQuietly(Snapshot with { Secrets = secrets, HookId = hook, HookUrl = null }).ConfigureAwait(true);
        await GitHubRepositoryIndexCoordinator.AddHookAsync(ServiceProvider, FullKey, hook).ConfigureAwait(true);
    }

    private async Task RegisterHookAsync(Uri url)
    {
        if (!IsPatAuth && Broker is { } broker && await broker.IsAvailableAsync().ConfigureAwait(true))
        {
            GitHubHookRegistered? registered = null;
            try
            {
                registered = await UseCredentialAsync<GitHubHookRegistered?>(async (credential, ct) =>
                {
                    if (!credential.Value.StartsWith("ghu_", StringComparison.Ordinal)) { return null; }
                    var installation = await _access.ResolveInstallationAsync(credential.Value, Snapshot.Owner, Snapshot.Name, ct).ConfigureAwait(true);
                    return installation is { } installationId
                        ? await broker.RegisterGitHubHookAsync(new GitHubHookRegistration(installationId, url.AbsoluteUri, credential.Value), ct).ConfigureAwait(true)
                        : null;
                }, CancellationToken.None).ConfigureAwait(true);
            }
            catch (HttpRequestException error)
            {
                GetLogger().LogWarning(error, "IntoChat Cloud did not register the hook of {ConnectionKey}; trying a repository webhook.", FullKey);
            }

            if (registered is not null)
            {
                await SaveQuietly(Snapshot with { BrokerInstallationId = registered.InstallationId, HookUrl = url.AbsoluteUri }).ConfigureAwait(true);
                return;
            }
        }

        var secret = await OpenSecretAsync(Snapshot.Secrets[HookSecretName]).ConfigureAwait(true);
        var hookId = await UseCredentialAsync<long?>(async (credential, ct) =>
            Snapshot.RepositoryHookId is { } existing && await Hooks.UpdateRepositoryHookAsync(credential.Value, Repository, existing, url, secret, ct).ConfigureAwait(true)
                ? existing
                : await Hooks.CreateRepositoryHookAsync(credential.Value, Repository, url, secret, ct).ConfigureAwait(true),
            CancellationToken.None).ConfigureAwait(true);
        if (hookId is null)
        {
            GetLogger().LogWarning("GitHub refused a webhook for {ConnectionKey}: live updates need permission to manage the repository's webhooks.", FullKey);
        }

        await SaveQuietly(Snapshot with { RepositoryHookId = hookId, BrokerInstallationId = null, HookUrl = hookId is null ? null : url.AbsoluteUri }).ConfigureAwait(true);
    }

    // One-shot: ask whoever holds the deliveries to send again what failed while this kernel was away, then reconcile once.
    private async Task CatchUpAsync()
    {
        var since = Snapshot.LastWebhookAt ?? Context.Time.GetUtcNow() - GitHubHooks.DeliveryRetention;
        try
        {
            if (Snapshot.BrokerInstallationId is { } installation && Broker is { } broker && await broker.IsAvailableAsync().ConfigureAwait(true))
            {
                await broker.CatchUpGitHubAsync(installation, since).ConfigureAwait(true);
            }
            else if (Snapshot.RepositoryHookId is { } hookId && IsDirectAuth)
            {
                await UseCredentialAsync((credential, ct) => Hooks.RedeliverRepositoryHookAsync(credential.Value, Repository, hookId, since, ct), CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is HttpRequestException or GitHubUnavailableException or GitHubAccessDeniedException)
        {
            GetLogger().LogWarning(error, "Asking for missed deliveries of {ConnectionKey} failed; the reconcile still runs.", FullKey);
        }

        await ReconcileOnceAsync(CancellationToken.None).ConfigureAwait(true);
    }

    // Another connection of this brain registers its hook again, asked as the GitHub module (RefreshHook is the module's).
    private async Task RefreshSiblingAsync(NeuronId sibling)
    {
        var edge = ServiceProvider?.GetService(typeof(EdgeAuthority)) as EdgeAuthority;
        using (edge?.Enter(edge.Module(GitHubModule.ManifestName, Id.Brain)))
        {
            var target = ServiceProvider?.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
                ? proxies.Get<IGitHubInbound>(sibling)
                : Get<IGitHubInbound>(sibling);
            await target.RefreshHook(force: true).ConfigureAwait(true);
        }
    }

    // The hook goes with the connection: the cloud route or the repository webhook, the index entries and the sealed secret.
    // Other connections of this brain on the same installation register again, since the cloud keeps one route per installation.
    private async Task RemoveHookAsync()
    {
        try
        {
            if (Snapshot.BrokerInstallationId is { } installation && Broker is { } broker && await broker.IsAvailableAsync().ConfigureAwait(true))
            {
                await broker.UnregisterGitHubHookAsync(installation).ConfigureAwait(true);
                foreach (var sibling in await GitHubRepositoryIndexCoordinator.HookedConnectionsAsync(ServiceProvider).ConfigureAwait(true))
                {
                    if (sibling != FullKey && sibling.StartsWith(Key.Brain + "/", StringComparison.Ordinal))
                    {
                        await RefreshSiblingAsync(new NeuronId(Id.Brain, GitHubModule.ManifestName, sibling[(Key.Brain.Length + 1)..])).ConfigureAwait(true);
                    }
                }
            }
            else if (Snapshot.RepositoryHookId is { } hookId)
            {
                await UseCredentialAsync<bool>(async (credential, ct) =>
                {
                    await Hooks.DeleteRepositoryHookAsync(credential.Value, Repository, hookId, ct).ConfigureAwait(true);
                    return true;
                }, CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogWarning(error, "Removing the hook of {ConnectionKey} failed; GitHub drops deliveries the hooks route no longer knows.", FullKey);
        }

        if (Snapshot.HookId is { Length: > 0 } hook)
        {
            await GitHubRepositoryIndexCoordinator.RemoveHookAsync(ServiceProvider, FullKey, hook).ConfigureAwait(true);
        }

        var secrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal);
        secrets.Remove(HookSecretName);
        await SaveQuietly(Snapshot with { Secrets = secrets, HookId = null, HookUrl = null, RepositoryHookId = null, BrokerInstallationId = null }).ConfigureAwait(true);
    }

    // Issue comments, labels and new issues are written as the IntoChat App's bot. A hosted kernel mints installation tokens
    // itself (App mode); a desktop subscribed under an installation asks the cloud for one, narrowed to this repository. Without a
    // cloud link the write falls back to the signed-in user's token.
    private Task<T> ExecuteIssueWriteAsync<T>(Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
        => Broker is { } broker && IsDirectAuth && !IsPatAuth && Snapshot.BrokerInstallationId is > 0 && Snapshot.RepositoryId > 0
            ? ExecuteAsBotAsync(broker, Snapshot.BrokerInstallationId.Value, action, ct)
            : ExecuteWithAuthAsync(action, ct);

    private async Task<T> ExecuteAsBotAsync<T>(IIntegrationCloudBroker broker, long installationId, Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        BrokerInstallationToken token;
        try
        {
            if (!await broker.IsAvailableAsync(ct).ConfigureAwait(true)) { return await ExecuteWithAuthAsync(action, ct).ConfigureAwait(true); }
            token = await broker.InstallationTokenAsync(new BrokerInstallationTokenRequest(installationId, [Snapshot.RepositoryId]), ct).ConfigureAwait(true);
        }
        catch (HttpRequestException error)
        {
            GetLogger().LogWarning(error, "The cloud did not mint a bot token for {ConnectionKey}; writing as the signed-in user.", FullKey);
            return await ExecuteWithAuthAsync(action, ct).ConfigureAwait(true);
        }

        var repository = Repository;
        using var scope = GitHubCredentialScope.UsePersonalAccessToken(repository.Key, token.Token);
        return await action(repository, ct).ConfigureAwait(true);
    }

    private string? ExistingOrDerivedTarget()
    {
        if (!string.IsNullOrWhiteSpace(Snapshot.Owner) && !string.IsNullOrWhiteSpace(Snapshot.Name))
        {
            return $"{Snapshot.Owner}/{Snapshot.Name}";
        }

        var decoded = Uri.UnescapeDataString(Key.Connection);
        return decoded.Contains('/', StringComparison.Ordinal) ? decoded : null;
    }

    internal static (string Token, string? Target, string? WebhookSecret) ParseDirectConnectPayload(string rawValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawValue);
        var trimmed = rawValue.Trim();

        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var token = TryReadJsonString(doc.RootElement, "token", "access_token", "accessToken", "pat");
                    if (string.IsNullOrWhiteSpace(token))
                    {
                        throw new GitHubUnavailableException("Provide a non-empty GitHub personal access token.");
                    }

                    var target = TryReadJsonString(doc.RootElement, "repo", "repository", "target");
                    var webhookSecret = TryReadJsonString(doc.RootElement, "webhookSecret", "webhook_secret");
                    return (token.Trim(), target?.Trim(), string.IsNullOrWhiteSpace(webhookSecret) ? null : webhookSecret.Trim());
                }
            }
            catch (JsonException)
            {
                throw new GitHubUnavailableException("Invalid JSON payload for GitHub PAT connection.");
            }
        }

        var pipeIdx = trimmed.IndexOf('|');
        if (pipeIdx > 0 && pipeIdx < trimmed.Length - 1)
        {
            var left = trimmed[..pipeIdx].Trim();
            var right = trimmed[(pipeIdx + 1)..].Trim();
            if (left.Contains('/', StringComparison.Ordinal) && right.Length > 0)
            {
                return (right, left, null);
            }
        }

        return (trimmed, null, null);
    }

    internal static bool IsGitHubUserOrPatToken(string? token) => GitHubMcpSync.IsGitHubUserOrPatToken(token);

    private static bool IsUserOAuthGrant(OAuthGrant grant)
    {
        if (string.Equals(grant.AuthMethodId, "user-oauth", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(TryExtractJsonProperty(grant.Response, "auth_kind", "authKind", "mode"), "user-oauth", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryExtractJsonProperty(string? json, params string[] keys)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? TryReadJsonString(doc.RootElement, keys) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TryReadJsonString(JsonElement obj, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (obj.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String)
            {
                return val.GetString();
            }
        }

        return null;
    }

    private static bool IsPersonalAccessTokenGrant(OAuthGrant grant)
    {
        if (string.Equals(grant.AuthMethodId, "pat", StringComparison.OrdinalIgnoreCase)
            || grant.AccessToken.StartsWith("github_pat_", StringComparison.Ordinal)
            || grant.AccessToken.StartsWith("ghp_", StringComparison.Ordinal))
        {
            return true;
        }

        return string.Equals(TryExtractJsonProperty(grant.Response, "auth_kind", "authKind", "mode"), "pat", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryExtractTargetFromResponse(string? response)
        => TryExtractJsonProperty(response, "target", "repository", "repo");

    private static string[] NormalizeLabels(string[]? labels)
        => labels is null
            ? []
            : labels
                .Where(static label => !string.IsNullOrWhiteSpace(label))
                .Select(static label => label.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

    private void RequireAvailable()
    {
        if (Snapshot.Status != ConnectionStatus.Connected)
        {
            throw new GitHubAccessDeniedException("Reconnect repository access before reading evidence.");
        }
    }

    private void RequireOwnBrain()
    {
        if (Context.Caller is not { } caller
            || (caller.Actor is not Actor.Kernel && caller.Brain.Value != Key.Brain))
        { throw new UnauthorizedAccessException($"Only the owning brain can deliver to connection github/{Key.Connection}."); }
    }

    private RepositoryView View() => new(
        Key.Connection,
        Snapshot.Status == ConnectionStatus.Connected,
        Snapshot.PullRequests,
        Snapshot.LastWebhookAt,
        !string.IsNullOrWhiteSpace(Snapshot.Owner) && !string.IsNullOrWhiteSpace(Snapshot.Name) ? $"{Snapshot.Owner}/{Snapshot.Name}" : null);
}
