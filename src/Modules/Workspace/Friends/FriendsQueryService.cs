using DigitalBrain;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static partial class FriendsQueryService
{
    public static async Task<FriendsDirectoryDto> BuildDirectoryAsync(
        BrainId ownBrain,
        FriendsRecord state,
        DateTimeOffset now,
        Func<Task<ProfileState?>> readProfileAsync,
        Func<Task<ThreadEntry[]>> listDirectThreadsAsync,
        ILogger logger,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var profile = await TryReadProfileAsync(readProfileAsync, ownBrain, logger).ConfigureAwait(true);
        var directEntries = await TryListThreadsAsync(listDirectThreadsAsync, ownBrain, logger).ConfigureAwait(true);
        var incoming = state.IncomingRequests ?? [];
        var outgoing = state.OutgoingRequests ?? [];
        var entries = BuildFriendEntries(ownBrain, state.Friends ?? [], incoming, outgoing, directEntries);

        var ownHandle = !string.IsNullOrWhiteSpace(profile?.Handle) ? FriendsDomain.NormalizeHandleInput(profile.Handle) : null;
        var ownDisplayName = !string.IsNullOrWhiteSpace(profile?.DisplayName) ? profile.DisplayName : !string.IsNullOrWhiteSpace(ownHandle) ? ownHandle : ownBrain.Value;
        return new FriendsDirectoryDto(ownHandle, ownDisplayName, entries, incoming, outgoing, FriendsDomain.ActiveCodes(state.Pending, now));
    }

    public static async Task<FriendHandleSearch> SearchHandlesAsync(
        FriendsRecord state,
        string prefix,
        int take,
        Func<string, int, Task<PublicProfileMetadata[]>> searchProfilesAsync,
        ILogger logger)
    {
        var normalized = FriendsDomain.NormalizeHandleInput(prefix);
        if (normalized.Length < 2) { return new FriendHandleSearch(normalized, []); }

        PublicProfileMetadata[] profiles;
        try { profiles = await searchProfilesAsync(normalized, Math.Clamp(take, 1, 25)).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogProfileSearchSkipped(logger, error, normalized);
            return new FriendHandleSearch(normalized, []);
        }

        return new FriendHandleSearch(normalized, MapSearchProfiles(state, profiles));
    }

    public static async Task<FriendHandleLookup> LookupHandleAsync(
        BrainId ownBrain,
        FriendsRecord state,
        string targetHandle,
        Func<string, Task<string?>> resolveHandleBrainAsync,
        Func<Task<ProfileState?>> readOwnProfileAsync,
        ILogger logger)
    {
        var raw = targetHandle?.Trim().TrimStart('@').Trim() ?? string.Empty;
        if (!FriendsDomain.TryNormalizeHandle(raw, out var normalized)) { return new FriendHandleLookup(raw, Found: false); }

        var resolvedBrainId = await resolveHandleBrainAsync(normalized).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(resolvedBrainId)) { return new FriendHandleLookup(normalized, Found: false); }

        var targetBrain = new BrainId(resolvedBrainId);
        var friends = state.Friends ?? [];
        var incoming = state.IncomingRequests ?? [];
        var outgoing = state.OutgoingRequests ?? [];
        var existingFriend = friends.FirstOrDefault(f => f.Brain == targetBrain);
        var hasPending = outgoing.Any(r => r.ToBrain == targetBrain && r.Status == FriendRequestStatus.Pending)
            || incoming.Any(r => r.FromBrain == targetBrain && r.Status == FriendRequestStatus.Pending);

        var displayName = await ResolveLookupDisplayNameAsync(ownBrain, targetBrain, normalized, existingFriend, incoming, readOwnProfileAsync, logger).ConfigureAwait(true);
        return new FriendHandleLookup(normalized, true, targetBrain, string.IsNullOrWhiteSpace(displayName) ? normalized : displayName, existingFriend is not null, hasPending);
    }

    private static async Task<ProfileState?> TryReadProfileAsync(Func<Task<ProfileState?>> readProfileAsync, BrainId ownBrain, ILogger logger)
    {
        try { return await readProfileAsync().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptionalProfileSkipped(logger, error, ownBrain.Value);
            return null;
        }
    }

    private static async Task<ThreadEntry[]> TryListThreadsAsync(Func<Task<ThreadEntry[]>> listDirectThreadsAsync, BrainId ownBrain, ILogger logger)
    {
        try { return await listDirectThreadsAsync().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptionalThreadsSkipped(logger, error, ownBrain.Value);
            return [];
        }
    }

    private static FriendEntryDto[] BuildFriendEntries(
        BrainId ownBrain, Friend[] friends, FriendRequest[] incoming, FriendRequest[] outgoing, ThreadEntry[] directEntries)
        => friends.Select(friend =>
        {
            var handle = FriendsDomain.ResolveFriendHandle(friend, incoming, outgoing);
            var displayName = !string.IsNullOrWhiteSpace(friend.Name) ? friend.Name : !string.IsNullOrWhiteSpace(handle) ? handle : friend.Account.Value;
            var directThreadId = FriendsDomain.ResolveDirectThreadId(ownBrain, friend, directEntries, handle);
            return new FriendEntryDto(friend.Account, friend.Brain, displayName, handle, friend.Since, directThreadId, friend.PublicKeys is not null, friend.AvatarUrl);
        })
        .OrderBy(static e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
        .ThenBy(static e => e.Account.Value, StringComparer.Ordinal)
        .ToArray();

    private static FriendHandleLookup[] MapSearchProfiles(FriendsRecord state, PublicProfileMetadata[] profiles)
    {
        var friends = state.Friends ?? [];
        var incoming = state.IncomingRequests ?? [];
        var outgoing = state.OutgoingRequests ?? [];
        var result = new List<FriendHandleLookup>(profiles.Length);
        foreach (var profile in profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Handle) || !BrainId.IsValid(profile.BrainId)) { continue; }
            var brain = new BrainId(profile.BrainId);
            result.Add(new FriendHandleLookup(
                profile.Handle, true, brain,
                string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.Handle : profile.DisplayName,
                friends.Any(friend => friend.Brain == brain),
                outgoing.Any(request => request.ToBrain == brain) || incoming.Any(request => request.FromBrain == brain),
                string.IsNullOrWhiteSpace(profile.AvatarUrl) ? null : profile.AvatarUrl));
        }
        return [.. result];
    }

    private static async Task<string?> ResolveLookupDisplayNameAsync(
        BrainId ownBrain, BrainId targetBrain, string normalized, Friend? existingFriend,
        FriendRequest[] incoming, Func<Task<ProfileState?>> readOwnProfileAsync, ILogger logger)
    {
        var displayName = existingFriend?.Name;
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = incoming.FirstOrDefault(r => r.FromBrain == targetBrain && !string.IsNullOrWhiteSpace(r.FromName))?.FromName;
        }
        if (string.IsNullOrWhiteSpace(displayName) && targetBrain == ownBrain)
        {
            try { displayName = (await readOwnProfileAsync().ConfigureAwait(true))?.DisplayName; }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogLookupProfileSkipped(logger, error, normalized);
            }
        }
        return displayName;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional profile read skipped while building friends directory for brain '{Brain}'.")]
    private static partial void LogOptionalProfileSkipped(ILogger logger, Exception error, string brain);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional direct-thread batch lookup skipped while building friends directory for brain '{Brain}'.")]
    private static partial void LogOptionalThreadsSkipped(ILogger logger, Exception error, string brain);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Public profile search skipped for '{Prefix}'.")]
    private static partial void LogProfileSearchSkipped(ILogger logger, Exception error, string prefix);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional own-profile read skipped during handle lookup for '@{Handle}'.")]
    private static partial void LogLookupProfileSkipped(ILogger logger, Exception error, string handle);
}
