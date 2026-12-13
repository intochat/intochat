using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Google.Gmail;

[DigitalBrain.Neurons.Neuron("gmail", State = "gmail")]
internal sealed class GmailNeuron()
    : ConnectionNeuron<GmailState>, IGmail, IGmailInbound
{
    internal const string LifecycleReminder = GmailLifecycleCoordinator.LifecycleReminder;

    private sealed record ToolAvailability(bool AcceptedMailbox, bool DraftReceipts);
    private volatile ToolAvailability _toolAvailability = new(false, false);
    private bool _grantAcceptancePending;
    private bool _acceptingGrant;
    private bool _grantWriteCommitted;
    private bool _recoveredDrafts;

    private GmailInboxReader? _inboxReader;
    private GmailDraftsCoordinator? _draftsCoordinator;
    private GmailLifecycleCoordinator? _lifecycleCoordinator;

    private IGmailApi Api => ServiceProvider.GetRequiredService<IGmailApi>();
    private DigitalBrain.Limits.IPolicies Policies => Brain.Get<DigitalBrain.Limits.IPolicies>("default");
    private TimeProvider GmailClock =>
        (ServiceProvider as IKeyedServiceProvider ?? ServiceProvider.GetService<IKeyedServiceProvider>())
        ?.GetKeyedService<TimeProvider>(GmailModule.ClockKey)
        ?? ServiceProvider.GetService<TimeProvider>()
        ?? Context.Time;
    private bool HasAcceptedMailbox => _toolAvailability.AcceptedMailbox;
    private bool HasDraftReceipts => _toolAvailability.DraftReceipts;
    private bool IsGrantReady => !_grantAcceptancePending && Snapshot.GrantGeneration > 0
        && Snapshot.Status != ConnectionStatus.Disconnected && Snapshot.Secrets.Count > 0
        && Snapshot.Account is not null && string.Equals(Snapshot.Account, Snapshot.BoundMailbox, StringComparison.OrdinalIgnoreCase);

    private bool IsMailboxTwinKey => !Id.Key.StartsWith("connection/", StringComparison.Ordinal)
        && Id.Key.Contains('@', StringComparison.Ordinal);

    private GmailInboxReader InboxReader => _inboxReader ??= new(
        () => Api,
        () => Snapshot,
        () => FullKey,
        () => GmailClock,
        () => _ = RequireCaller(),
        EnsureGrantBindingAsync,
        GrantFailure,
        PayerAccountAsync,
        EnterGoogleTrace,
        NewCallContext,
        UseCredentialAsync,
        UseCredentialAsync,
        ProviderFailure,
        Failure);

    private GmailDraftsCoordinator DraftsCoordinator => _draftsCoordinator ??= new(
        () => Api,
        () => Policies,
        ServiceProvider.GetRequiredService<ILogger<GmailNeuron>>,
        () => Snapshot,
        () => GmailClock,
        CallerScope,
        EnsureGrantBindingAsync,
        GrantFailure,
        SaveGmailStateAsync,
        PayerAccountAsync,
        EnterGoogleTrace,
        NewCallContext,
        UseCredentialAsync,
        ProviderFailure,
        Failure);

    private GmailLifecycleCoordinator Lifecycle => _lifecycleCoordinator ??= new(
        () => ServiceProvider,
        () => Api,
        () => Snapshot,
        () => Key.Brain,
        () => FullKey,
        () => IsGrantReady,
        () => GmailClock,
        () => Context.Reminders,
        () => _ = RequireCaller(),
        EnsureGrantBindingAsync,
        SaveGmailStateAsync,
        SaveGmailStateAsync,
        MarkFailing,
        MarkExpired,
        DispatchWakeupAsync,
        PayerAccountAsync,
        EnterGoogleTrace,
        NewCallContext,
        UseCredentialAsync,
        UseCredentialAsync,
        UseCredentialAsync);

    private async Task DispatchWakeupAsync(MailReceived signal)
    {
        if (!IsMailboxTwinKey && GmailPubSub.ValidMailbox(signal.EmailAddress))
        {
            await Brain.Get<IGmailInbound>(signal.EmailAddress.Trim().ToLowerInvariant())
                .PublishMailboxWakeup(signal);
        }
        else
        {
            await PublishAsync(signal);
        }
    }

    public async Task<GmailInboxResult> ReadInbox(GmailInboxRequest request, CancellationToken ct = default)
    {
        if (IsMailboxTwinKey)
        {
            var resolved = await TryResolveMailboxConnectionAsync(ct);
            return resolved is not null
                ? await resolved.ReadInbox(request, ct)
                : GmailInboxResult.FromFailure(Failure("connection_required"));
        }

        return await InboxReader.ReadInboxAsync(request, ct);
    }

    public async Task<GmailMessageResult> ReadMessage(GmailMessageRequest request, CancellationToken ct = default)
    {
        if (IsMailboxTwinKey)
        {
            var resolved = await TryResolveMailboxConnectionAsync(ct);
            return resolved is not null
                ? await resolved.ReadMessage(request, ct)
                : GmailMessageResult.FromFailure(Failure("connection_required"));
        }

        return await InboxReader.ReadMessageAsync(request, ct);
    }

    public async Task<GmailDraftPreviewResult> PreviewDraft(GmailDraftRequest request, CancellationToken ct = default)
    {
        if (IsMailboxTwinKey)
        {
            var resolved = await TryResolveMailboxConnectionAsync(ct);
            return resolved is not null
                ? await resolved.PreviewDraft(request, ct)
                : GmailDraftPreviewResult.FromFailure(Failure("connection_required"));
        }

        return await DraftsCoordinator.PreviewDraftAsync(request, ct);
    }

    public async Task<GmailDraftCreationResult> CreateDraft(GmailCreateDraftRequest request, CancellationToken ct = default)
    {
        if (IsMailboxTwinKey)
        {
            var resolved = await TryResolveMailboxConnectionAsync(ct);
            return resolved is not null
                ? await resolved.CreateDraft(request, ct)
                : GmailDraftCreationResult.FromFailure(Failure("connection_required"));
        }

        return await DraftsCoordinator.CreateDraftAsync(request, ct);
    }

    public async Task<GmailDraftOperationResult> GetDraftOperation(GmailDraftOperationRequest request, CancellationToken ct = default)
    {
        if (IsMailboxTwinKey)
        {
            var resolved = await TryResolveMailboxConnectionAsync(ct);
            return resolved is not null
                ? await resolved.GetDraftOperation(request, ct)
                : GmailDraftOperationResult.FromFailure(Failure("connection_required"));
        }

        return await DraftsCoordinator.GetDraftOperationAsync(request, ct);
    }

    public async Task<ToolSet> Tools(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (IsMailboxTwinKey)
        {
            var resolved = await TryResolveMailboxConnectionAsync(ct);
            return resolved is not null ? await resolved.Tools(ct) : new ToolSet("Gmail", []);
        }

        return GmailToolDispatcher.Describe(HasAcceptedMailbox, HasDraftReceipts);
    }

    public async Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
    {
        RequireCaller();
        ct.ThrowIfCancellationRequested();
        if (IsMailboxTwinKey)
        {
            var resolved = await TryResolveMailboxConnectionAsync(ct);
            return resolved is not null
                ? await resolved.Run(tool, arguments, ct)
                : GmailToolDispatcher.FailureResponse(Failure("connection_required"));
        }

        return await GmailToolDispatcher.RunAsync(
            tool,
            arguments,
            InboxReader.ReadInboxAsync,
            DraftsCoordinator.PreviewDraftAsync,
            DraftsCoordinator.CreateDraftAsync,
            DraftsCoordinator.GetDraftOperationAsync,
            ct);
    }

    protected override async Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant)
    {
        using var trace = EnterGoogleTrace(await PayerAccountAsync());
        var result = await Api.ProfileAsync(grant.AccessToken, NewCallContext(), CancellationToken.None);
        if (result.Value is not { } profile || !GmailPubSub.ValidMailbox(profile.EmailAddress))
        { throw new GmailUnavailableException("Google did not verify the mailbox identity. Reconnect Gmail."); }
        await PrepareGrantBindingAsync(profile.EmailAddress, grant.AuthMethodId, profile.HistoryId);
        return grant;
    }

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        using var trace = EnterGoogleTrace(await PayerAccountAsync());
        var result = await Api.ProfileAsync(credential.Value, NewCallContext(), ct);
        if (result.Value is { } profile)
        {
            return string.Equals(profile.EmailAddress, Snapshot.Account, StringComparison.OrdinalIgnoreCase)
                ? ConnectionProbeResult.Connected() : ConnectionProbeResult.Expired("The Gmail token belongs to another mailbox.");
        }
        return result.Failure!.Kind is GoogleApiFailureKind.ReconsentRequired or GoogleApiFailureKind.Forbidden
            ? ConnectionProbeResult.Expired("The Gmail access token was refused.")
            : ConnectionProbeResult.Failing($"Google could not complete the profile check (HTTP {result.Failure.StatusCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unavailable"}).");
    }

    protected override async Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
    {
        try
        {
            var grant = await base.RefreshAsync(credential, ct);
            using var response = JsonDocument.Parse(grant.Response);
            return response.RootElement.TryGetProperty("scope", out _) ? grant : grant with { Scopes = Snapshot.Scopes };
        }
        catch (OAuthTokenExchangeException error)
        { throw new GmailCredentialException(error.Failure == OAuthTokenFailure.ReconsentRequired ? "reconsent_required" : "provider_unavailable"); }
        catch (JsonException) { throw new GmailCredentialException("provider_unavailable"); }
    }

    protected override async Task OnConnectedAsync()
    {
        CompleteGrantBinding();
        await Lifecycle.RecoverLifecycleAsync(CancellationToken.None);
        using var trace = EnterGoogleTrace(await PayerAccountAsync());
        await Lifecycle.RenewWatchIfDueAsync(CancellationToken.None);
    }

    protected override async Task OnDisconnectedAsync()
    {
        var previousMailbox = Snapshot.BoundMailbox ?? Snapshot.Account;
        await SaveGmailStateAsync(next =>
        {
            next.Watch = null;
            next.History = null;
            next.BoundMailbox = null;
            next.GrantGeneration = checked(next.GrantGeneration + 1);
            next.DraftPreviews = [];
        });
        await UpdateMailboxIndexAsync(previousMailbox, null);
        await Lifecycle.RemoveReminderAsync();
    }

    internal Task RecoverLifecycleAsync(CancellationToken ct) => Lifecycle.RecoverLifecycleAsync(ct);

    protected override Task OnReminder(string reminderName, CancellationToken cancellationToken)
        => Lifecycle.OnReminderAsync(reminderName);

    public Task<GmailPushAcceptance> AcceptWatchPush(GmailWatchPush push)
        => Lifecycle.AcceptWatchPushAsync(push);

    public async Task PublishMailboxWakeup(MailReceived wakeup)
    {
        ArgumentNullException.ThrowIfNull(wakeup);
        RequireSameBrain(MailboxRefused);
        if (!IsMailboxTwinKey)
        {
            return;
        }

        await Publish(wakeup);
    }

    protected override Task Activated(CancellationToken cancellationToken) => Lifecycle.RecoverLifecycleAsync(cancellationToken);

    private async Task<IGmail?> TryResolveMailboxConnectionAsync(CancellationToken ct)
    {
        RequireSameBrain(MailboxRefused);
        ct.ThrowIfCancellationRequested();
        var mailbox = Id.Key.Trim().ToLowerInvariant();
        if (Context.ClassOf(GmailMailboxIndex.Type) is not null)
        {
            var indexedKeys = await Brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(mailbox))
                .Read();
            if (indexedKeys.Length > 0)
            {
                return Brain.Get<IGmail>(StripBrainPrefix(indexedKeys[0]));
            }
        }

        if (Context.ClassOf(DigitalBrain.Capabilities.Connections.Catalog.IConnectionCatalog.TypeName) is not null)
        {
            var connections = await Brain.Get<DigitalBrain.Capabilities.Connections.Requests.IConnectionRequests>()
                .ListConnections();
            var matched = connections.FirstOrDefault(c =>
                string.Equals(c.Kind, GmailModule.Gmail.Id, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.Account, mailbox, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                return Brain.Get<IGmail>(StripBrainPrefix(matched.Neuron));
            }
        }

        return null;
    }

    private string StripBrainPrefix(string fullOrRelativeKey)
    {
        var prefix = Id.Brain.Value + "/";
        return fullOrRelativeKey.StartsWith(prefix, StringComparison.Ordinal) && fullOrRelativeKey.Length > prefix.Length
            ? fullOrRelativeKey[prefix.Length..]
            : fullOrRelativeKey;
    }

    internal async Task UpdateMailboxIndexAsync(string? previousMailbox, string? nextMailbox)
    {
        if (IsMailboxTwinKey || Context.ClassOf(GmailMailboxIndex.Type) is null)
        {
            return;
        }

        var prev = string.IsNullOrWhiteSpace(previousMailbox) ? null : previousMailbox.Trim().ToLowerInvariant();
        var next = string.IsNullOrWhiteSpace(nextMailbox) ? null : nextMailbox.Trim().ToLowerInvariant();
        if (prev is not null && !string.Equals(prev, next, StringComparison.Ordinal))
        {
            await Brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(prev))
                .Remove(Id.Key);
        }

        if (next is not null)
        {
            await Brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(next))
                .Add(Id.Key);
        }
    }

    internal Task SaveGmailStateAsync(Action<GmailState> change)
    {
        var next = Snapshot.Copy();
        change(next);
        return SaveQuietly(next);
    }

    internal Task SaveGmailStateAsync(Func<GmailState, GmailState> change)
    {
        var next = change(Snapshot);
        return SaveQuietly(next);
    }

    public override async Task<ConnectionView> AcceptGrant(OAuthGrant grant)
    {
        var before = Snapshot.Copy();
        _acceptingGrant = true;
        _grantWriteCommitted = false;
        try { return await base.AcceptGrant(grant); }
        catch
        {
            if (!_grantWriteCommitted)
            {
                await SaveQuietly(before);
                _grantAcceptancePending = true;
                PublishToolAvailability();
            }
            throw;
        }
        finally { _acceptingGrant = false; }
    }

    protected override void OnCommitted()
    {
        if (_acceptingGrant)
        {
            _grantWriteCommitted = true;
            _grantAcceptancePending = false;
        }
        PublishToolAvailability();
    }

    private void PublishToolAvailability() => _toolAvailability = new(IsGrantReady, Snapshot.DraftOperations.Length > 0);

    internal async Task PrepareGrantBindingAsync(string mailbox, string authMethodId, string? historyId = null)
    {
        var previousMailbox = Snapshot.BoundMailbox;
        if (authMethodId == "google-oauth-compose" && previousMailbox is { } previous
            && !string.Equals(previous, mailbox, StringComparison.OrdinalIgnoreCase))
        { throw new GmailUnavailableException("Compose consent must use the mailbox already selected by this connection."); }
        _grantAcceptancePending = true;
        var nextGen = checked(Snapshot.GrantGeneration + 1);
        var next = Snapshot with
        {
            GrantGeneration = nextGen,
            BoundMailbox = mailbox,
            Account = mailbox,
            PageTokenKey = RandomNumberGenerator.GetBytes(32),
            DraftPreviews = [],
            History = historyId is not null ? new(mailbox, nextGen, historyId, null, null, false, null) : Snapshot.History,
            Watch = null,
        };
        await SaveQuietly(next);
        await UpdateMailboxIndexAsync(previousMailbox, mailbox);
        PublishToolAvailability();
    }

    private void CompleteGrantBinding()
    {
        _grantAcceptancePending = false;
        PublishToolAvailability();
    }

    private async Task EnsureGrantBindingAsync()
    {
        if (_grantAcceptancePending) { return; }
        if (Snapshot.Status != ConnectionStatus.Disconnected && Snapshot.Secrets.Count > 0 && Snapshot.Account is { } mailbox)
        {
            if (Snapshot.GrantGeneration == 0 || Snapshot.PageTokenKey.Length != 32
                || !string.Equals(Snapshot.BoundMailbox, mailbox, StringComparison.OrdinalIgnoreCase))
            {
                var previousMailbox = Snapshot.BoundMailbox;
                await SaveGmailStateAsync(next =>
                {
                    next.GrantGeneration = checked(next.GrantGeneration + 1);
                    next.BoundMailbox = mailbox;
                    next.PageTokenKey = RandomNumberGenerator.GetBytes(32);
                    next.DraftPreviews = [];
                });
                await UpdateMailboxIndexAsync(previousMailbox, mailbox);
            }
            else
            {
                await UpdateMailboxIndexAsync(null, mailbox);
            }
        }
        if (!_recoveredDrafts)
        {
            var now = GmailClock.GetUtcNow();
            if (Snapshot.DraftOperations.Any(operation => operation.Value.Status == GmailDraftOperationStatus.Pending))
            {
                await SaveGmailStateAsync(next => next.DraftOperations = [.. next.DraftOperations.Select(operation =>
                    operation.Value.Status == GmailDraftOperationStatus.Pending
                        ? operation with { Value = operation.Value with { Status = GmailDraftOperationStatus.Unknown,
                            Failure = Failure("outcome_unknown"), UpdatedAt = now, RetainUntil = null } }
                        : operation)]);
            }
            _recoveredDrafts = true;
        }
        PublishToolAvailability();
    }

    private static UnauthorizedAccessException MailboxRefused() => new("The selected Gmail connection is called only by a caller of its own brain.");

    private string CallerScope()
    {
        var caller = RequireSameBrain(MailboxRefused);
        return JsonSerializer.Serialize(new[] { CallerRules.ActsFor(caller), CallerRules.IsApp(caller, out var app) ? app : null, caller.For?.Principal }, IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.StringArray);
    }

    private Task<string> PayerAccountAsync()
        => PayerOf(RequireSameBrain(MailboxRefused), Key.Brain, VerifiedOwnerAccount);

    private async Task<string?> VerifiedOwnerAccount(string brain)
        => ServiceProvider.GetService<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient>() is { } identity
            ? (await IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwners.VerifiedOwnerAsync(identity, brain))?.AccountId
            : null;

    internal static async Task<string> PayerOf(Caller caller, string brain, Func<string, Task<string?>> verifiedOwnerAccount)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(verifiedOwnerAccount);
        if (caller.For is { } person) { return person.Account; }
        if (caller.Actor is Actor.Scheduler && caller.Brain.Value == brain
            && await verifiedOwnerAccount(brain) is { Length: > 0 } owner) { return owner; }
        throw new UnauthorizedAccessException("Gmail work without a person runs only as the scheduler of a brain with a recorded owner.");
    }

    private IDisposable EnterGoogleTrace(string payer)
    {
        var trace = TraceContext.Current;
        if (trace is not null && (trace.BrainId != Key.Brain || trace.PayerAccountId != payer))
        { throw new UnauthorizedAccessException("The Gmail invocation trace does not belong to the trusted caller."); }
        return TraceContext.Enter(trace ?? TraceContext.Begin(payer, Key.Brain, TraceContext.OriginOf(Key.Brain, FullKey)));
    }

    private GoogleCallContext NewCallContext(string? invocationId = null)
        => new(Funding.OwnConnection, new(Neuron: FullKey), invocationId ?? Guid.NewGuid().ToString("N"));

    private GmailFailure? GrantFailure(bool compose = false)
    {
        if (_grantAcceptancePending) { return Failure("provider_unavailable"); }
        if (!IsGrantReady) { return Failure("connection_required"); }
        var scopes = Snapshot.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!scopes.Contains(GmailScopes.Read, StringComparer.Ordinal)
            || compose && !scopes.Contains("https://www.googleapis.com/auth/gmail.compose", StringComparer.Ordinal))
        { return Failure("reconsent_required"); }
        return null;
    }

    private static GmailFailure Failure(string code, DateTimeOffset? retryAt = null) => new(code, code switch
    {
        "invalid_input" => "Check the request fields.",
        "connection_required" => "Connect the selected Gmail mailbox first.",
        "reconsent_required" => "Reconnect the selected mailbox with the required Gmail permissions.",
        "not_found" => "The item is not available to this caller. A missing receipt does not prove that no draft was created.",
        "rate_limited" => "The provider or connection is at its current work limit. Retry only when safe.",
        "preview_expired" => "This preview expired. Prepare a new preview before creating a draft.",
        "request_conflict" => "This request ID or preview is already bound to different draft work.",
        "outcome_unknown" => "The draft outcome cannot be confirmed durably. Do not automatically create another draft.",
        "budget_exhausted" => "The invocation has no remaining budget.",
        "cancelled_before_dispatch" => "The draft request was cancelled before dispatch.",
        _ => "Gmail is unavailable. Reads can be retried; check draft receipts before retrying a mutation.",
    }, [], retryAt);

    private static GmailFailure ProviderFailure(GoogleApiFailure failure) => Failure(failure.Kind switch
    {
        GoogleApiFailureKind.InvalidRequest => "invalid_input",
        GoogleApiFailureKind.ReconsentRequired or GoogleApiFailureKind.Forbidden => "reconsent_required",
        GoogleApiFailureKind.NotFound => "not_found",
        GoogleApiFailureKind.RateLimited => "rate_limited",
        _ => "provider_unavailable",
    }, failure.RetryAt);
}
