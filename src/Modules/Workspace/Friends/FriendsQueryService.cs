using DigitalBrain;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Stateless CQRS read projection service for <see cref="FriendsNeuron"/>.
/// Resolves directory snapshots in a single <see cref="IThreadDirectory.List"/> call (zero N+1
/// <see cref="IConversation.State"/> fanouts) and resolves <c>@handle</c> lookups via <c>IHandleDirectory</c>
/// without any raw <c>Orleans.IGrainFactory</c> bypass.
/// </summary>
internal static class FriendsQueryService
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

        ProfileState? profile = null;
        try
        {
            profile = await readProfileAsync().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Optional profile read skipped while building friends directory for brain '{Brain}'.", ownBrain.Value);
        }

        ThreadEntry[] directEntries = [];
        try
        {
            directEntries = await listDirectThreadsAsync().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Optional direct-thread batch lookup skipped while building friends directory for brain '{Brain}'.", ownBrain.Value);
        }

        var incoming = state.IncomingRequests ?? [];
        var outgoing = state.OutgoingRequests ?? [];
        var friends = state.Friends ?? [];

        var entries = friends
            .Select(friend =>
            {
                var handle = FriendsDomain.ResolveFriendHandle(friend, incoming, outgoing);
                var displayName = !string.IsNullOrWhiteSpace(friend.Name)
                    ? friend.Name
                    : !string.IsNullOrWhiteSpace(handle) ? handle : friend.Account.Value;
                var directThreadId = FriendsDomain.ResolveDirectThreadId(ownBrain, friend, directEntries, handle);
                return new FriendEntryDto(
                    Account: friend.Account,
                    Brain: friend.Brain,
                    DisplayName: displayName,
                    Handle: handle,
                    Since: friend.Since,
                    DirectThreadId: directThreadId,
                    HasPublicKeys: friend.PublicKeys is not null,
                    AvatarUrl: friend.AvatarUrl);
            })
            .OrderBy(static e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static e => e.Account.Value, StringComparer.Ordinal)
            .ToArray();

        var ownHandle = !string.IsNullOrWhiteSpace(profile?.Handle)
            ? FriendsDomain.NormalizeHandleInput(profile.Handle)
            : null;
        var ownDisplayName = !string.IsNullOrWhiteSpace(profile?.DisplayName)
            ? profile.DisplayName
            : !string.IsNullOrWhiteSpace(ownHandle) ? ownHandle : ownBrain.Value;

        var activeCodes = FriendsDomain.ActiveCodes(state.Pending, now);

        return new FriendsDirectoryDto(
            OwnHandle: ownHandle,
            OwnDisplayName: ownDisplayName,
            Friends: entries,
            IncomingRequests: incoming,
            OutgoingRequests: outgoing,
            ActiveCodes: activeCodes);
    }

    public static async Task<FriendHandleSearch> SearchHandlesAsync(
        FriendsRecord state,
        string prefix,
        int take,
        Func<string, int, Task<PublicProfileMetadata[]>> searchProfilesAsync,
        ILogger logger)
    {
        var normalized = FriendsDomain.NormalizeHandleInput(prefix);
        if (normalized.Length < 2)
        {
            return new FriendHandleSearch(normalized, []);
        }

        PublicProfileMetadata[] profiles;
        try
        {
            profiles = await searchProfilesAsync(normalized, Math.Clamp(take, 1, 25)).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Public profile search skipped for '{Prefix}'.", normalized);
            return new FriendHandleSearch(normalized, []);
        }

        var friends = state.Friends ?? [];
        var incoming = state.IncomingRequests ?? [];
        var outgoing = state.OutgoingRequests ?? [];
        var result = new List<FriendHandleLookup>(profiles.Length);
        foreach (var profile in profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Handle) || !BrainId.IsValid(profile.BrainId))
            {
                continue;
            }

            var brain = new BrainId(profile.BrainId);
            result.Add(new FriendHandleLookup(
                Handle: profile.Handle,
                Found: true,
                Brain: brain,
                DisplayName: string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.Handle : profile.DisplayName,
                AlreadyFriend: friends.Any(friend => friend.Brain == brain),
                HasPendingRequest: outgoing.Any(request => request.ToBrain == brain)
                    || incoming.Any(request => request.FromBrain == brain),
                AvatarUrl: string.IsNullOrWhiteSpace(profile.AvatarUrl) ? null : profile.AvatarUrl));
        }

        return new FriendHandleSearch(normalized, [.. result]);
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
        if (!FriendsDomain.TryNormalizeHandle(raw, out var normalized))
        {
            return new FriendHandleLookup(raw, Found: false);
        }

        var resolvedBrainId = await resolveHandleBrainAsync(normalized).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(resolvedBrainId))
        {
            return new FriendHandleLookup(normalized, Found: false);
        }

        var targetBrain = new BrainId(resolvedBrainId);
        var friends = state.Friends ?? [];
        var incoming = state.IncomingRequests ?? [];
        var outgoing = state.OutgoingRequests ?? [];

        var existingFriend = friends.FirstOrDefault(f => f.Brain == targetBrain);
        var alreadyFriend = existingFriend is not null;
        var hasPending = outgoing.Any(r => r.ToBrain == targetBrain && r.Status == FriendRequestStatus.Pending)
            || incoming.Any(r => r.FromBrain == targetBrain && r.Status == FriendRequestStatus.Pending);

        string? displayName = existingFriend?.Name;
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = incoming.FirstOrDefault(r => r.FromBrain == targetBrain && !string.IsNullOrWhiteSpace(r.FromName))?.FromName;
        }

        if (string.IsNullOrWhiteSpace(displayName) && targetBrain == ownBrain)
        {
            try
            {
                displayName = (await readOwnProfileAsync().ConfigureAwait(true))?.DisplayName;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogDebug(error, "Optional own-profile read skipped during handle lookup for '@{Handle}'.", normalized);
            }
        }

        return new FriendHandleLookup(
            Handle: normalized,
            Found: true,
            Brain: targetBrain,
            DisplayName: string.IsNullOrWhiteSpace(displayName) ? normalized : displayName,
            AlreadyFriend: alreadyFriend,
            HasPendingRequest: hasPending);
    }
}
