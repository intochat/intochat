using IntoChat.Sdk.AI.Agents;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal sealed class TalkTicketStore(TimeProvider? clock = null)
{
    internal static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);
    private const int MaxPendingTickets = 4_096;
    internal const int MaxTicketsPerPrincipal = 32;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Entry> _tickets = new(StringComparer.Ordinal);

    private sealed record Entry(Caller Caller, ConversationId Conversation, DateTimeOffset ExpiresAt);

    public (string Ticket, int ExpiresInSeconds) Issue(Caller caller, ConversationId conversation)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var now = _clock.GetUtcNow();
        PruneExpired(now);

        if (_tickets.Count >= MaxPendingTickets)
        {
            throw new InvalidOperationException("Too many pending voice tickets; try again shortly.");
        }

        var principalKey = caller.For?.Principal ?? caller.Brain.Value;
        var activeForPrincipal = _tickets.Values.Count(v =>
            string.Equals(v.Caller.For?.Principal ?? v.Caller.Brain.Value, principalKey, StringComparison.Ordinal)
            && v.ExpiresAt > now);
        if (activeForPrincipal >= MaxTicketsPerPrincipal)
        {
            throw new InvalidOperationException("Too many active voice tickets for this account; try again shortly.");
        }

        var ticket = CreateOpaqueToken();
        _tickets[ticket] = new Entry(caller, conversation, now + DefaultTtl);
        return (ticket, (int)DefaultTtl.TotalSeconds);
    }

    public bool TryRedeem(string? ticket, ConversationId conversation, [NotNullWhen(true)] out Caller? caller)
    {
        caller = null;
        if (string.IsNullOrWhiteSpace(ticket) || !_tickets.TryRemove(ticket.Trim(), out var entry))
        {
            return false;
        }

        if (entry.ExpiresAt <= _clock.GetUtcNow() || entry.Conversation != conversation)
        {
            return false;
        }

        caller = entry.Caller;
        return true;
    }

    private static string CreateOpaqueToken()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Base64Url.EncodeToString(bytes);
    }

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (var pair in _tickets)
        {
            if (pair.Value.ExpiresAt <= now) { _tickets.TryRemove(pair.Key, out _); }
        }
    }
}
