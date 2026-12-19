using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Limits;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Google.Gmail;

[Neuron("gmail", State = "gmail")]
internal sealed class GmailNeuron() : ConnectionNeuron<GmailState>, IGmail, IGmailInbound, IGmailNeuronContext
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
    private IPolicies Policies => Brain.Get<IPolicies>("default");
    private TimeProvider GmailClock => (ServiceProvider as IKeyedServiceProvider ?? ServiceProvider.GetService<IKeyedServiceProvider>())
        ?.GetKeyedService<TimeProvider>(GmailModule.ClockKey) ?? ServiceProvider.GetService<TimeProvider>() ?? Context.Time;
    private bool HasAcceptedMailbox => _toolAvailability.AcceptedMailbox;
    private bool HasDraftReceipts => _toolAvailability.DraftReceipts;
    private bool IsGrantReady => !_grantAcceptancePending && Snapshot.GrantGeneration > 0 && Snapshot.Status != ConnectionStatus.Disconnected
        && Snapshot.Secrets.Count > 0 && Snapshot.Account is not null && string.Equals(Snapshot.Account, Snapshot.BoundMailbox, StringComparison.OrdinalIgnoreCase);
    private bool IsMailboxTwinKey => !Id.Key.StartsWith("connection/", StringComparison.Ordinal) && Id.Key.Contains('@', StringComparison.Ordinal);

    private GmailInboxReader InboxReader => _inboxReader ??= new(this);
    private GmailDraftsCoordinator DraftsCoordinator => _draftsCoordinator ??= new(this);
    private GmailLifecycleCoordinator Lifecycle => _lifecycleCoordinator ??= new(this);

    IServiceProvider IGmailNeuronContext.Services => ServiceProvider;
    IGmailApi IGmailNeuronContext.Api => Api;
    IPolicies IGmailNeuronContext.Policies => Policies;
    ILogger IGmailNeuronContext.Logger => ServiceProvider.GetRequiredService<ILogger<GmailNeuron>>();
    GmailState IGmailNeuronContext.Snapshot => Snapshot;
    string IGmailNeuronContext.BrainId => Key.Brain;
    string IGmailNeuronContext.FullKey => FullKey;
    bool IGmailNeuronContext.IsGrantReady => IsGrantReady;
    TimeProvider IGmailNeuronContext.Clock => GmailClock;
    IReminders IGmailNeuronContext.Reminders => Context.Reminders;
    string IGmailNeuronContext.CallerScope => CallerScope();
    Caller IGmailNeuronContext.RequireCaller() => RequireCaller();
    Task IGmailNeuronContext.EnsureGrantBindingAsync() => EnsureGrantBindingAsync();
    GmailFailure? IGmailNeuronContext.GrantFailure(bool compose) => GrantFailure(compose);
    Task IGmailNeuronContext.SaveStateAsync(Action<GmailState> change) => SaveGmailStateAsync(change);
    Task IGmailNeuronContext.SaveStateTransformAsync(Func<GmailState, GmailState> change) => SaveGmailStateAsync(change);
    Task IGmailNeuronContext.MarkFailingAsync(string reason) => MarkFailing(reason);
    Task IGmailNeuronContext.MarkExpiredAsync(string reason) => MarkExpired(reason);
    Task IGmailNeuronContext.DispatchWakeupAsync(MailReceived signal) => DispatchWakeupAsync(signal);
    Task<string> IGmailNeuronContext.PayerAccountAsync() => PayerAccountAsync();
    IDisposable IGmailNeuronContext.EnterGoogleTrace(string payer) => EnterGoogleTrace(payer);
    GoogleCallContext IGmailNeuronContext.NewCallContext(string? invocationId) => NewCallContext(invocationId);
    Task<T> IGmailNeuronContext.UseCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> action, CancellationToken ct) => UseCredentialAsync(action, ct);
    Task IGmailNeuronContext.DispatchLifecycleRunAsync(Trace? trace, Func<Task> action)
        => ServiceProvider.GetRequiredService<IBrainOwnerDispatch>().RunAsync(Key.Brain, FullKey, action, trace, CancellationToken.None);

    async Task<string?> IGmailNeuronContext.ReadPubSubTopicAsync(CancellationToken ct)
    {
        var integration = await ServiceProvider.GetRequiredService<IModuleIntegrations<GmailModule>>().Get("google-pubsub").ReadAsync(ct).ConfigureAwait(true);
        return integration.Status == IntegrationStatus.Ready && integration.Settings.TryGetValue("TopicName", out var topic) && !string.IsNullOrWhiteSpace(topic) ? topic : null;
    }

    private Task DispatchWakeupAsync(MailReceived signal) => !IsMailboxTwinKey && GmailPubSub.ValidMailbox(signal.EmailAddress)
        ? Brain.Get<IGmailInbound>(signal.EmailAddress.Trim().ToLowerInvariant()).PublishMailboxWakeup(signal)
        : PublishAsync(signal);

    public async Task<GmailInboxResult> ReadInbox(GmailInboxRequest request, CancellationToken ct = default)
        => IsMailboxTwinKey
            ? (await TryResolveMailboxConnectionAsync(ct) is { } r ? await r.ReadInbox(request, ct) : GmailInboxResult.FromFailure(GmailFailureMapper.Failure("connection_required")))
            : await InboxReader.ReadInboxAsync(request, ct);

    public async Task<GmailMessageResult> ReadMessage(GmailMessageRequest request, CancellationToken ct = default)
        => IsMailboxTwinKey
            ? (await TryResolveMailboxConnectionAsync(ct) is { } r ? await r.ReadMessage(request, ct) : GmailMessageResult.FromFailure(GmailFailureMapper.Failure("connection_required")))
            : await InboxReader.ReadMessageAsync(request, ct);

    public async Task<GmailDraftPreviewResult> PreviewDraft(GmailDraftRequest request, CancellationToken ct = default)
        => IsMailboxTwinKey
            ? (await TryResolveMailboxConnectionAsync(ct) is { } r ? await r.PreviewDraft(request, ct) : GmailDraftPreviewResult.FromFailure(GmailFailureMapper.Failure("connection_required")))
            : await DraftsCoordinator.PreviewDraftAsync(request, ct);

    public async Task<GmailDraftCreationResult> CreateDraft(GmailCreateDraftRequest request, CancellationToken ct = default)
        => IsMailboxTwinKey
            ? (await TryResolveMailboxConnectionAsync(ct) is { } r ? await r.CreateDraft(request, ct) : GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("connection_required")))
            : await DraftsCoordinator.CreateDraftAsync(request, ct);

    public async Task<GmailDraftOperationResult> GetDraftOperation(GmailDraftOperationRequest request, CancellationToken ct = default)
        => IsMailboxTwinKey
            ? (await TryResolveMailboxConnectionAsync(ct) is { } r ? await r.GetDraftOperation(request, ct) : GmailDraftOperationResult.FromFailure(GmailFailureMapper.Failure("connection_required")))
            : await DraftsCoordinator.GetDraftOperationAsync(request, ct);

    public async Task<ToolSet> Tools(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return IsMailboxTwinKey
            ? (await TryResolveMailboxConnectionAsync(ct) is { } r ? await r.Tools(ct) : new ToolSet("Gmail", []))
            : GmailToolDispatcher.Describe(HasAcceptedMailbox, HasDraftReceipts);
    }

    public async Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
    {
        RequireCaller();
        ct.ThrowIfCancellationRequested();
        if (IsMailboxTwinKey)
        {
            return await TryResolveMailboxConnectionAsync(ct) is { } resolved
                ? await resolved.Run(tool, arguments, ct)
                : GmailToolDispatcher.FailureResponse(GmailFailureMapper.Failure("connection_required"));
        }
        return await GmailToolDispatcher.RunAsync(tool, arguments, InboxReader.ReadInboxAsync, DraftsCoordinator.PreviewDraftAsync, DraftsCoordinator.CreateDraftAsync, DraftsCoordinator.GetDraftOperationAsync, ct);
    }

    protected override async Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant)
    {
        using var trace = EnterGoogleTrace(await PayerAccountAsync());
        var result = await Api.ProfileAsync(grant.AccessToken, NewCallContext(), CancellationToken.None);
        if (result.Value is not { } profile || !GmailPubSub.ValidMailbox(profile.EmailAddress)) { throw new GmailUnavailableException("Google did not verify the mailbox identity. Reconnect Gmail."); }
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
            : ConnectionProbeResult.Failing($"Google could not complete the profile check (HTTP {result.Failure.StatusCode?.ToString(CultureInfo.InvariantCulture) ?? "unavailable"}).");
    }

    protected override async Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
    {
        try
        {
            var grant = await base.RefreshAsync(credential, ct);
            using var response = JsonDocument.Parse(grant.Response);
            return response.RootElement.TryGetProperty("scope", out _) ? grant : grant with { Scopes = Snapshot.Scopes };
        }
        catch (OAuthTokenExchangeException error) { throw new GmailCredentialException(error.Failure == OAuthTokenFailure.ReconsentRequired ? "reconsent_required" : "provider_unavailable"); }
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
        await SaveGmailStateAsync(static next => { next.Watch = null; next.History = null; next.BoundMailbox = null; next.GrantGeneration = checked(next.GrantGeneration + 1); next.DraftPreviews = []; });
        await GmailGrantManager.UpdateMailboxIndexAsync(IsMailboxTwinKey, Context, Brain, Id.Key, previousMailbox, null);
        await Lifecycle.RemoveReminderAsync();
    }

    internal Task RecoverLifecycleAsync(CancellationToken ct) => Lifecycle.RecoverLifecycleAsync(ct);
    protected override Task OnReminder(string reminderName, CancellationToken cancellationToken) => Lifecycle.OnReminderAsync(reminderName);
    public Task<GmailPushAcceptance> AcceptWatchPush(GmailWatchPush push) => Lifecycle.AcceptWatchPushAsync(push);
    public async Task PublishMailboxWakeup(MailReceived wakeup)
    {
        ArgumentNullException.ThrowIfNull(wakeup);
        RequireSameBrain(GmailFailureMapper.MailboxRefused);
        if (IsMailboxTwinKey) { await Publish(wakeup); }
    }
    protected override Task Activated(CancellationToken cancellationToken) => Lifecycle.RecoverLifecycleAsync(cancellationToken);

    private Task<IGmail?> TryResolveMailboxConnectionAsync(CancellationToken ct)
    {
        RequireSameBrain(GmailFailureMapper.MailboxRefused);
        return GmailGrantManager.TryResolveMailboxConnectionAsync(Context, Brain, Id.Brain, Id.Key, ct);
    }

    internal Task SaveGmailStateAsync(Action<GmailState> change) { var next = Snapshot.Copy(); change(next); return SaveQuietly(next); }
    internal Task SaveGmailStateAsync(Func<GmailState, GmailState> change) => SaveQuietly(change(Snapshot));

    public override async Task<ConnectionView> AcceptGrant(OAuthGrant grant)
    {
        var before = Snapshot.Copy();
        _acceptingGrant = true;
        _grantWriteCommitted = false;
        try { return await base.AcceptGrant(grant); }
        catch
        {
            if (!_grantWriteCommitted) { await SaveQuietly(before); _grantAcceptancePending = true; PublishToolAvailability(); }
            throw;
        }
        finally { _acceptingGrant = false; }
    }

    protected override void OnCommitted() { if (_acceptingGrant) { _grantWriteCommitted = true; _grantAcceptancePending = false; } PublishToolAvailability(); }
    private void PublishToolAvailability() => _toolAvailability = new(IsGrantReady, Snapshot.DraftOperations.Length > 0);

    internal async Task PrepareGrantBindingAsync(string mailbox, string authMethodId, string? historyId = null)
    {
        var previousMailbox = Snapshot.BoundMailbox;
        if (authMethodId == "google-oauth-compose" && previousMailbox is { } previous && !string.Equals(previous, mailbox, StringComparison.OrdinalIgnoreCase))
        { throw new GmailUnavailableException("Compose consent must use the mailbox already selected by this connection."); }
        _grantAcceptancePending = true;
        var nextGen = checked(Snapshot.GrantGeneration + 1);
        await SaveQuietly(Snapshot with
        {
            GrantGeneration = nextGen, BoundMailbox = mailbox, Account = mailbox, PageTokenKey = RandomNumberGenerator.GetBytes(32), DraftPreviews = [],
            History = historyId is not null ? new(mailbox, nextGen, historyId, null, null, false, null) : Snapshot.History, Watch = null,
        });
        await GmailGrantManager.UpdateMailboxIndexAsync(IsMailboxTwinKey, Context, Brain, Id.Key, previousMailbox, mailbox);
        PublishToolAvailability();
    }

    private void CompleteGrantBinding() { _grantAcceptancePending = false; PublishToolAvailability(); }

    private async Task EnsureGrantBindingAsync()
    {
        if (_grantAcceptancePending) { return; }
        if (Snapshot.Status != ConnectionStatus.Disconnected && Snapshot.Secrets.Count > 0 && Snapshot.Account is { } mailbox)
        {
            if (Snapshot.GrantGeneration == 0 || Snapshot.PageTokenKey.Length != 32 || !string.Equals(Snapshot.BoundMailbox, mailbox, StringComparison.OrdinalIgnoreCase))
            {
                var previousMailbox = Snapshot.BoundMailbox;
                await SaveGmailStateAsync(next => { next.GrantGeneration = checked(next.GrantGeneration + 1); next.BoundMailbox = mailbox; next.PageTokenKey = RandomNumberGenerator.GetBytes(32); next.DraftPreviews = []; });
                await GmailGrantManager.UpdateMailboxIndexAsync(IsMailboxTwinKey, Context, Brain, Id.Key, previousMailbox, mailbox);
            }
            else { await GmailGrantManager.UpdateMailboxIndexAsync(IsMailboxTwinKey, Context, Brain, Id.Key, null, mailbox); }
        }
        if (!_recoveredDrafts)
        {
            var now = GmailClock.GetUtcNow();
            if (Snapshot.DraftOperations.Any(static op => op.Value.Status == GmailDraftOperationStatus.Pending))
            {
                await SaveGmailStateAsync(next => next.DraftOperations = [.. next.DraftOperations.Select(op => op.Value.Status == GmailDraftOperationStatus.Pending
                    ? op with { Value = op.Value with { Status = GmailDraftOperationStatus.Unknown, Failure = GmailFailureMapper.Failure("outcome_unknown"), UpdatedAt = now, RetainUntil = null } } : op)]);
            }
            _recoveredDrafts = true;
        }
        PublishToolAvailability();
    }

    private string CallerScope()
    {
        var caller = RequireSameBrain(GmailFailureMapper.MailboxRefused);
        return JsonSerializer.Serialize(new[] { CallerRules.ActsFor(caller), CallerRules.IsApp(caller, out var app) ? app : null, caller.For?.Principal }, PluginsPascalJsonContext.Default.StringArray);
    }

    private Task<string> PayerAccountAsync() => PayerOf(RequireSameBrain(GmailFailureMapper.MailboxRefused), Key.Brain, VerifiedOwnerAccountAsync);
    private async Task<string?> VerifiedOwnerAccountAsync(string brain)
        => ServiceProvider.GetService<IIdentityClient>() is { } identity ? (await BrainOwners.VerifiedOwnerAsync(identity, brain))?.AccountId : null;

    internal static async Task<string> PayerOf(Caller caller, string brain, Func<string, Task<string?>> verifiedOwnerAccount)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(verifiedOwnerAccount);
        if (caller.For is { } person) { return person.Account; }
        if (caller.Actor is Actor.Scheduler && caller.Brain.Value == brain && await verifiedOwnerAccount(brain) is { Length: > 0 } owner) { return owner; }
        throw new UnauthorizedAccessException("Gmail work without a person runs only as the scheduler of a brain with a recorded owner.");
    }

    private IDisposable EnterGoogleTrace(string payer)
    {
        var trace = TraceContext.Current;
        if (trace is not null && (trace.BrainId != Key.Brain || trace.PayerAccountId != payer))
        { throw new UnauthorizedAccessException("The Gmail invocation trace does not belong to the trusted caller."); }
        return TraceContext.Enter(trace ?? TraceContext.Begin(payer, Key.Brain, TraceContext.OriginOf(Key.Brain, FullKey)));
    }

    private GoogleCallContext NewCallContext(string? invocationId = null) => new(Funding.OwnConnection, new(Neuron: FullKey), invocationId ?? Guid.NewGuid().ToString("N"));

    private GmailFailure? GrantFailure(bool compose = false)
    {
        if (_grantAcceptancePending) { return GmailFailureMapper.Failure("provider_unavailable"); }
        if (!IsGrantReady) { return GmailFailureMapper.Failure("connection_required"); }
        var scopes = Snapshot.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!scopes.Contains(GmailScopes.Read, StringComparer.Ordinal)
            || (compose && !scopes.Contains("https://www.googleapis.com/auth/gmail.compose", StringComparer.Ordinal)))
        { return GmailFailureMapper.Failure("reconsent_required"); }
        return null;
    }
}
