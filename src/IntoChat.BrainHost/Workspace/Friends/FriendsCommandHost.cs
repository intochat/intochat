using DigitalBrain;
using IntoChat.Components;
using IntoChat.Invocation;
using IntoChat.Modules.Identity.Contracts.Codes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal sealed record FriendsCommandHost(
    BrainId OwnBrain,
    IServiceProvider Services,
    IBrainOwners Owners,
    ICodeBook Book,
    IOffers Offers,
    Func<FriendsRecord> GetState,
    Func<DateTimeOffset> UtcNow,
    Func<FriendsRecord, Task> StoreAsync,
    Func<FriendsRecord, Signal[], Task> SaveAsync,
    Func<Task<ProfileState>> ReadProfileAsync,
    Func<Task<BrainPublicKeys>> EnsurePublicKeysAsync,
    Func<BrainId, IFriends> OfferedPeerFriends,
    Func<string, Task<string?>> ResolveHandleBrainAsync,
    Func<BrainId, CancellationToken, ValueTask<string?>> ResolveFriendAccountAsync,
    ILogger Logger)
{
    public IBrainRelayClient? TryGetRelayClient()
        => Services.GetService<IBrainRelayClientProvider>()?.TryGetClient()
            ?? Services.GetService<IBrainRelayClient>();

    public string? ResolveRelayHint()
        => Services.GetService<IBrainRelayClientProvider>()?.RelayBaseUri?.GetLeftPart(UriPartial.Authority);
}
