/*
# Friends
Role: Shell
Shipped: true
Operations: open, refresh, set-tab, edit-handle, edit-note, edit-redeem-code, lookup-handle, send-request, accept-request, decline-request, mint-code, redeem-code, unfriend, open-dm, begin-share-experience, cancel-share, share-experience

Social roster and friendship handshake screen for IntoChat OS: manage connected friends, send and accept
@handle friend requests, mint and redeem 15-minute single-use Friend Codes, open E2EE DMs, and share Experiences.
*/
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Friends;

/// <summary>
/// Friends screen (<c>app.friends</c>): manages connected friends, incoming/outgoing <c>@handle</c> friend requests,
/// <c>@handle</c> search, 15-minute single-use <c>FriendCode</c> minting/redemption, and 1-click Open DM / Share Experience actions.
/// </summary>
[Neuron("app.friends")]
[DigitalBrain.Access.OwnerSurface]
[Screen("app.friends", Title = "Friends", Icon = "users", Category = "Social", Dock = 4)]
public sealed class FriendsApp : AggregateScreen<FriendsAppState>, INavigatedTo<FriendsNavArgs>
{
    public const string AppName = "friends";

    static FriendsApp()
    {
        RuntimeProtocol.Register(FriendsAppJsonContext.Default);
    }

    private readonly ILogger<FriendsApp>? _logger;
    private readonly global::Orleans.IGrainFactory? _grains;

    public FriendsApp() : this(null, null) { }

    [ActivatorUtilitiesConstructor]
    public FriendsApp(ILogger<FriendsApp>? logger = null, global::Orleans.IGrainFactory? grains = null)
    {
        _logger = logger;
        _grains = grains;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<FriendsApp>(
        AppName,
        "1.0.0",
        description: "Manage connected friends, @handle friend requests, 15-minute Friend Codes, DMs, and Experience sharing.",
        operations:
        [
            new("open", "Open Friends (pass 'requests' or 'codes' to select a tab)."),
            new("refresh", "Refresh friends list and pending requests."),
        ]);

    protected override string Title => "Friends";

    public View Render() => PreviewView(State);

    private ILogger Log => _logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<FriendsApp>.Instance;

    private IFriends? FriendsDirectory => OptionalBrainNeuron<IFriends>(FriendsDefaults.KeyPart);
    private IThreadDirectory? ThreadsDirectory => OptionalBrainNeuron<IThreadDirectory>(IThreadDirectory.DefaultKey);
    private IMarketplace? MarketplaceDirectory => _grains?.GetGrain<IMarketplace>(IMarketplace.Key);

    private T? OptionalBrainNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    private T? OptionalSystemNeuron<T>(string neuronType, string key) where T : class
    {
        if (Context.ClassOf(neuronType) is null)
        {
            return null;
        }

        var id = new NeuronId(BrainId.System("system"), neuronType, key);
        return Brain.Get<T>(id);
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        if (Context.ClassOf(FriendsDefaults.TypeName) is not null)
        {
            await Follow<IFriends, FriendAdded>(FriendsDefaults.KeyPart);
            await Follow<IFriends, FriendRemoved>(FriendsDefaults.KeyPart);
            await Follow<IFriends, FriendRequestReceived>(FriendsDefaults.KeyPart);
        }
        await RefreshCoreAsync(State);
    }

    public new FriendsAppState State => base.State;

    [On] public Task OnFriendAdded(FriendAdded _) => RefreshCoreAsync(State);
    [On] public Task OnFriendRemoved(FriendRemoved _) => RefreshCoreAsync(State);
    [On] public Task OnFriendRequestReceived(FriendRequestReceived _) => RefreshCoreAsync(State);

    protected override Node Render(FriendsAppState state) => FriendsViewRenderer.Render(state);

    public async Task OnNavigatedTo(NavigationArrival<FriendsNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        ActiveTransition = ViewTransition.Normalize(arrival.Transition);
        var args = arrival.Args ?? new FriendsNavArgs();

        var next = State with
        {
            Tab = NormalizeTab(args.Tab ?? State.Tab),
            HandleQuery = string.IsNullOrWhiteSpace(args.Handle) ? State.HandleQuery : args.Handle.Trim(),
            RedeemCodeInput = string.IsNullOrWhiteSpace(args.Code) ? State.RedeemCodeInput : args.Code.Trim(),
            Error = null,
        };

        await RefreshCoreAsync(next);
    }

    [On]
    public Task Open(FriendsOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var token = (request.Input ?? request.View ?? request.Section ?? string.Empty).Trim().ToLowerInvariant();
        var tab = token is "requests" or "codes" or "friends" ? token : State.Tab;
        return RefreshCoreAsync(State with { Tab = tab, Error = null });
    }

    [On]
    public Task Refresh(FriendsRefresh request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RefreshCoreAsync(State with { Error = null, Status = "Friends refreshed." });
    }

    [On]
    public Task SetTab(FriendsSetTab request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { Tab = NormalizeTab(request.Tab), Error = null });
    }

    [On]
    public Task EditHandle(FriendsEditHandle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { HandleQuery = request.Value ?? string.Empty, Error = null });
    }

    [On]
    public Task EditNote(FriendsEditNote request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { RequestNote = request.Value ?? string.Empty, Error = null });
    }

    [On]
    public Task EditRedeemCode(FriendsEditRedeemCode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { RedeemCodeInput = request.Value ?? string.Empty, Error = null });
    }

    [On]
    public async Task LookupHandle(FriendsLookupHandle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var raw = (request.Handle ?? State.HandleQuery).Trim();
        if (string.IsNullOrWhiteSpace(raw) || FriendsDirectory is not { } friends)
        {
            await Show(State with { Error = "Enter an @handle to look up." });
            return;
        }

        try
        {
            var lookup = await friends.LookupHandle(raw);
            await Show(State with { HandleQuery = raw, LookupResult = lookup, Error = null });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    [On]
    public async Task SendRequest(FriendsSendRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var handle = (request.Handle ?? State.HandleQuery).Trim();
        var note = request.Note ?? State.RequestNote;
        if (string.IsNullOrWhiteSpace(handle))
        {
            await Show(State with { Error = "Enter an @handle to send a friend request." });
            return;
        }

        if (FriendsDirectory is not { } friends)
        {
            await Show(State with { Error = "Friends directory is unavailable in this brain." });
            return;
        }

        try
        {
            var sent = await friends.SendFriendRequest(handle, string.IsNullOrWhiteSpace(note) ? null : note.Trim());
            await RefreshCoreAsync(State with
            {
                HandleQuery = string.Empty,
                RequestNote = string.Empty,
                LookupResult = null,
                Error = null,
                Status = $"Friend request sent to @{sent.ToHandle}.",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    [On]
    public async Task AcceptRequest(FriendsAcceptRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.RequestId) || FriendsDirectory is not { } friends)
        {
            return;
        }

        try
        {
            var accepted = await friends.AcceptFriendRequest(request.RequestId.Trim());
            await RefreshCoreAsync(State with
            {
                Error = null,
                Status = $"Connected with {accepted.Name} (@{accepted.Account.Value}).",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    [On]
    public async Task DeclineRequest(FriendsDeclineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.RequestId) || FriendsDirectory is not { } friends)
        {
            return;
        }

        try
        {
            await friends.DeclineFriendRequest(request.RequestId.Trim());
            await RefreshCoreAsync(State with
            {
                Error = null,
                Status = "Friend request declined.",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    [On]
    public async Task MintCode(FriendsMintCode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (FriendsDirectory is not { } friends)
        {
            await Show(State with { Error = "Friends directory is unavailable in this brain." });
            return;
        }

        try
        {
            var code = await friends.MintShortCode();
            await Show(State with
            {
                GeneratedCode = code.Value,
                GeneratedCodeExpiresAt = Context.Time.GetUtcNow().AddMinutes(15),
                Error = null,
                Status = $"Generated 15-minute Friend Code: {code.Value}",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    [On]
    public async Task RedeemCode(FriendsRedeemCode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var raw = (request.Code ?? State.RedeemCodeInput).Trim();
        if (!Code.TryParse(raw, out var code))
        {
            await Show(State with { Error = "Enter a valid 12-character Friend Code (e.g. ABCD-EFGH-JKMN)." });
            return;
        }

        if (FriendsDirectory is not { } friends)
        {
            await Show(State with { Error = "Friends directory is unavailable in this brain." });
            return;
        }

        try
        {
            var added = await friends.Redeem(code);
            await RefreshCoreAsync(State with
            {
                RedeemCodeInput = string.Empty,
                Error = null,
                Status = $"Connected with {added.Name} (@{added.Account.Value}).",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    [On]
    public async Task Unfriend(FriendsUnfriend request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Account) || FriendsDirectory is not { } friends)
        {
            return;
        }

        try
        {
            await friends.Unfriend(new AccountId(request.Account.Trim()));
            await RefreshCoreAsync(State with
            {
                Error = null,
                Status = $"Removed {request.Account.Trim()} from friends.",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    [On]
    public async Task OpenDm(FriendsOpenDm request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Account))
        {
            return;
        }

        var friend = await ResolveFriendAsync(request.Account.Trim());
        if (friend is null)
        {
            await Show(State with { Error = $"Friend '{request.Account}' was not found." });
            return;
        }

        try
        {
            var (entryId, _) = await EnsureDirectMessageAsync(friend);
            var openUri = AppSignals.OpenApp("ino", new InoNavArgs(ConversationId: entryId)).Arg;
            var dmIds = new Dictionary<string, string>(State.FriendDmIds ?? [], StringComparer.OrdinalIgnoreCase)
            {
                [friend.Account.Value] = entryId,
            };

            await Show(State with
            {
                FriendDmIds = dmIds,
                ActiveDmTitle = friend.Name,
                ActiveDmUri = openUri,
                Error = null,
                Status = $"Direct message thread with {friend.Name} is ready.",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    [On]
    public async Task BeginShareExperience(FriendsBeginShareExperience request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Account))
        {
            return;
        }

        ExperienceManifest[] experiences = [];
        if (MarketplaceDirectory is { } marketplace)
        {
            try { experiences = await marketplace.ListExperiences(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional ListExperiences skipped."); }
        }

        await Show(State with
        {
            ShareTargetAccount = request.Account.Trim(),
            ShareableExperiences = experiences,
            Error = null,
        });
    }

    [On]
    public Task CancelShare(FriendsCancelShare request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { ShareTargetAccount = null, Error = null });
    }

    [On]
    public async Task ShareExperience(FriendsShareExperience request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var account = request.Account?.Trim() ?? State.ShareTargetAccount;
        var experienceId = request.ExperienceId?.Trim();
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(experienceId))
        {
            return;
        }

        var friend = await ResolveFriendAsync(account);
        if (friend is null)
        {
            await Show(State with { Error = $"Friend '{account}' was not found." });
            return;
        }

        if (MarketplaceDirectory is not { } marketplace)
        {
            await Show(State with { Error = "Marketplace is unavailable in this host." });
            return;
        }

        try
        {
            var bundle = await marketplace.ReadExperience(experienceId);
            if (bundle is null)
            {
                await Show(State with { Error = $"Experience '{experienceId}' was not found." });
                return;
            }

            var (entryId, threadId) = await EnsureDirectMessageAsync(friend);
            var payload = bundle.ToSharePayload();
            var messageText = InoThread.EmbedExperienceShare(
                $"Shared Experience: {payload.Title} (v{payload.Version})",
                payload);

            var conversation = ResolveConversation(entryId, threadId);
            await conversation.PostUserMessage(messageText);

            var openUri = AppSignals.OpenApp("ino", new InoNavArgs(ConversationId: entryId)).Arg;
            var dmIds = new Dictionary<string, string>(State.FriendDmIds ?? [], StringComparer.OrdinalIgnoreCase)
            {
                [friend.Account.Value] = entryId,
            };

            await Show(State with
            {
                ShareTargetAccount = null,
                FriendDmIds = dmIds,
                ActiveDmTitle = friend.Name,
                ActiveDmUri = openUri,
                Error = null,
                Status = $"Shared '{payload.Title}' in DM with {friend.Name}.",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogSwallowed(error, "FriendsApp operation failed.");
            await Show(State with { Error = error.Message });
        }
    }

    private async Task<Friend?> ResolveFriendAsync(string accountOrName)
    {
        static Friend? Match(Friend[] list, string query)
        {
            var clean = query.Trim().TrimStart('@');
            return list.FirstOrDefault(f =>
                string.Equals(f.Account.Value, clean, StringComparison.OrdinalIgnoreCase)
                || string.Equals(f.Name, clean, StringComparison.OrdinalIgnoreCase)
                || string.Equals(f.Brain.Value, clean, StringComparison.OrdinalIgnoreCase));
        }

        if (Match(State.Friends ?? [], accountOrName) is { } cached)
        {
            return cached;
        }

        if (FriendsDirectory is { } dir)
        {
            try
            {
                var fresh = await dir.List();
                return Match(fresh, accountOrName);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional IFriends.List refresh skipped.");
            }
        }

        return null;
    }

    private IConversation ResolveConversation(string entryId, NeuronId? threadId)
        => threadId is { } tid && tid.Brain != Id.Brain
            ? Brain.Get<IConversation>(tid)
            : Brain.Get<IConversation>(threadId is { } localTid ? localTid.Key : IConversation.KeyOf(ConversationId.Parse(entryId)));

    private async Task<ThreadEntry?> FindDirectMessageEntryAsync(ThreadEntry[] entries, Friend friend)
    {
        foreach (var entry in entries)
        {
            if (entry.Kind != ThreadKind.DirectPerson)
            {
                continue;
            }

            if (entry.Thread is { } remoteThread
                && remoteThread.Brain != Id.Brain
                && string.Equals(remoteThread.Brain.Value, friend.Brain.Value, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }

            try
            {
                var state = await ResolveConversation(entry.Id, entry.Thread).State();
                var hasParticipant = state.Participants
                    .OfType<Participant.Human>()
                    .Any(p => string.Equals(p.Account.Value, friend.Account.Value, StringComparison.OrdinalIgnoreCase));
                if (hasParticipant)
                {
                    return entry;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Skipping unreachable DirectPerson thread '{ThreadId}' during participant lookup.", entry.Id);
            }
        }

        return null;
    }

    private async Task<(string EntryId, NeuronId? ThreadId)> EnsureDirectMessageAsync(Friend friend)
    {
        if (ThreadsDirectory is not { } threads)
        {
            throw new InvalidOperationException("Conversation directory is unavailable in this brain.");
        }

        var shelf = await threads.Shelf();
        if (State.FriendDmIds is not null
            && State.FriendDmIds.TryGetValue(friend.Account.Value, out var mappedEntryId)
            && shelf.Entries.FirstOrDefault(e => e.Kind == ThreadKind.DirectPerson && string.Equals(e.Id, mappedEntryId, StringComparison.Ordinal)) is { } mapped)
        {
            return (mapped.Id, mapped.Thread);
        }

        var existing = await FindDirectMessageEntryAsync(shelf.Entries, friend);
        if (existing is not null)
        {
            return (existing.Id, existing.Thread);
        }

        var title = string.IsNullOrWhiteSpace(friend.Name) ? friend.Account.Value : friend.Name;
        var roomId = await threads.CreateShared(title, ThreadKind.DirectPerson);
        var conversation = Brain.Get<IConversation>(roomId.Key);
        await conversation.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.DirectPerson, title);
        await conversation.Invite(friend.Account, friend.Brain);
        var entryId = Threads.EntryIdFor(Id.Brain, roomId);
        await threads.Open(entryId);
        return (entryId, roomId);
    }

    private async Task RefreshCoreAsync(FriendsAppState basis)
    {
        Friend[] friends = basis.Friends ?? [];
        FriendRequest[] incoming = basis.IncomingRequests ?? [];
        FriendRequest[] outgoing = basis.OutgoingRequests ?? [];
        var dmIds = new Dictionary<string, string>(basis.FriendDmIds ?? [], StringComparer.OrdinalIgnoreCase);

        if (FriendsDirectory is { } dir)
        {
            try { friends = await dir.List(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional IFriends.List skipped."); }

            try { incoming = await dir.IncomingRequests(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional IFriends.IncomingRequests skipped."); }

            try { outgoing = await dir.OutgoingRequests(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional IFriends.OutgoingRequests skipped."); }
        }

        if (ThreadsDirectory is { } threads)
        {
            try
            {
                var shelf = await threads.Shelf();
                var directEntries = shelf.Entries.Where(static e => e.Kind == ThreadKind.DirectPerson).ToArray();
                foreach (var friend in friends)
                {
                    if (dmIds.TryGetValue(friend.Account.Value, out var mappedId)
                        && directEntries.Any(e => string.Equals(e.Id, mappedId, StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    var match = await FindDirectMessageEntryAsync(directEntries, friend);
                    if (match is not null)
                    {
                        dmIds[friend.Account.Value] = match.Id;
                    }
                    else
                    {
                        dmIds.Remove(friend.Account.Value);
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional IThreadDirectory.Shelf skipped.");
            }
        }

        await Show(basis with
        {
            Friends = friends,
            IncomingRequests = incoming,
            OutgoingRequests = outgoing,
            FriendDmIds = dmIds,
        });
    }

    private static string NormalizeTab(string? tab) => tab?.Trim().ToLowerInvariant() switch
    {
        "requests" => "requests",
        "codes" => "codes",
        _ => "friends",
    };
}
