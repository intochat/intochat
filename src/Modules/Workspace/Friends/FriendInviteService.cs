using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using IntoChat.OS.Runtime;

namespace IntoChat.OS.Modules.Apps;

internal static class FriendInviteService
{
    public sealed record MintedInvite(Code Code, PendingFriendCode Pending);

    public static async Task<MintedInvite> MintAsync(
        ICodeBook book,
        BrainId brainId,
        DateTimeOffset now,
        TimeSpan validity,
        IBrainRelayClient? relay,
        IBrainKeySigner? signer,
        string? relayHint,
        bool isShortCode = false)
    {
        var code = Code.New();
        var expires = now + validity;
        var hash = await book.Bind(code, CodePurpose.Friend, brainId, "", expires).ConfigureAwait(true);

        string? cloudCodeHash = null;
        if (relay is not null && signer is not null)
        {
            cloudCodeHash = FriendCodeBundleSigner.ComputeCodeHash(code.Value);
            var bundle = await FriendCodeBundleSigner.SignAsync(cloudCodeHash, brainId, signer, expires, relayHint).ConfigureAwait(true);
            await relay.PublishFriendCodeAsync(bundle).ConfigureAwait(true);
        }

        return new MintedInvite(code, new PendingFriendCode(hash, expires, cloudCodeHash, code.Value, isShortCode));
    }
}
