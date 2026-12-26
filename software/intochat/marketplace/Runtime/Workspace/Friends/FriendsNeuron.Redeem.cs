using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Identity.Friends;
using System.Security.Cryptography;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Friends;

internal sealed partial class FriendsNeuron
{
    private async Task<(BrainId Brain, string AcceptedHash, BrainPublicKeys? BundleKeys, string? BundleRelayHint)> ResolveRedeemTargetAsync(
        FriendRoster roster, Code code, DateTimeOffset now)
    {
        if (!Code.TryParse(code.Value, out var normalized)) { throw await RecordMissAsync(roster, now); }
        var hash = await codeBook.HashOf(normalized);
        var target = await codeBook.Find(CodePurpose.Friend, hash);
        if (target is not null && target.Brain != Id.Brain) { return (target.Brain, hash, null, null); }
        if (target is null && RelayClient is { } relay)
        {
            var cloudHash = FriendCodeBundleSigner.ComputeCodeHash(normalized.Value);
            FriendCodeBundle? bundle;
            try { bundle = await relay.ResolveFriendCodeAsync(cloudHash); }
            catch (CryptographicException) { throw await RecordMissAsync(roster, now); }

            if (bundle is not null && string.Equals(bundle.CodeHash, cloudHash, StringComparison.Ordinal)
                && bundle.BrainId != Id.Brain && FriendCodeBundleSigner.Verify(bundle, now))
            {
                return (bundle.BrainId, cloudHash, bundle.ToPublicKeys(), string.IsNullOrWhiteSpace(bundle.RelayOrigin) ? null : bundle.RelayOrigin.Trim());
            }
        }
        throw await RecordMissAsync(roster, now);
    }

    private async Task<Friend> AcceptWithPeerAsync(
        FriendRoster roster, BrainId targetBrain, string acceptedHash, BrainPublicKeys? bundleKeys, string owner, DateTimeOffset now)
    {
        var (myName, myAvatar) = await ReadSelfProfileAsync(owner);
        var myKeys = await KeySigner.GetPublicKeysAsync(Id.Brain);
        using var transientScope = bundleKeys is not null && KeyDirectory is { } dir
            ? await dir.BeginTransientHandshakeKeyAsync(Id.Brain, targetBrain, bundleKeys)
            : null;
        try { return await ResolveAnyBrain<IFriends>(FriendsDefaults.Id(targetBrain.Value)).Accepted(acceptedHash, myName, myKeys, RelayHint, myAvatar); }
        catch (UnauthorizedAccessException) { await RecordMissAsync(roster, now); throw; }
    }

    private async Task<Friend> BuildRedeemedFriendAsync(
        BrainId targetBrain, BrainPublicKeys? bundleKeys, string? bundleRelayHint, Friend theirs, DateTimeOffset now)
    {
        if (theirs.PublicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(theirs.PublicKeys);
            if (bundleKeys is not null && !bundleKeys.Matches(theirs.PublicKeys))
            {
                throw new CryptographicException($"Accepted friend keys from '{targetBrain.Value}' did not match the signed rendezvous bundle.");
            }
        }
        var account = await owners.OwnerAccount(targetBrain);
        if (string.IsNullOrWhiteSpace(account)) { account = theirs.Account.Value; }
        if (string.IsNullOrWhiteSpace(account)) { throw PersonActs.Refused(); }

        return new Friend(
            new AccountId(account), targetBrain, !string.IsNullOrWhiteSpace(theirs.Name) ? theirs.Name : account, now,
            theirs.PublicKeys ?? bundleKeys,
            !string.IsNullOrWhiteSpace(theirs.RelayHint) ? theirs.RelayHint.Trim() : bundleRelayHint,
            string.IsNullOrWhiteSpace(theirs.AvatarUrl) ? null : theirs.AvatarUrl.Trim());
    }

    private async Task ConsumeCloudCodeBestEffortAsync(PendingFriendCode match)
    {
        await codeBook.Spend(match.Hash);
        if (match.CloudCodeHash is null || RelayClient is not { } relay) { return; }
        try { await relay.RevokeFriendCodeAsync(match.CloudCodeHash); }
        catch (Exception error) when (error is not OperationCanceledException) { LogCloudConsumeFailed(logger, error, Id.Brain.Value); }
    }

    private async Task<Friend> BuildOwnCardAsync(BrainPublicKeys myKeys, DateTimeOffset now)
    {
        var (myName, myAvatar) = await ReadSelfProfileAsync(Id.Brain.Value);
        var myAccount = await owners.OwnerAccount(Id.Brain) ?? Id.Brain.Value;
        return new Friend(new AccountId(myAccount), Id.Brain, myName, now, myKeys, RelayHint, myAvatar);
    }

    private async Task<(string Name, string? Avatar)> ReadSelfProfileAsync(string fallback)
    {
        if (!this.HasContract("os.profile")) { return (fallback, null); }
        using var _ = AsFriendsModule();
        var me = await ResolveAnyBrain<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile")).Read();
        var name = !string.IsNullOrWhiteSpace(me.DisplayName) ? me.DisplayName : !string.IsNullOrWhiteSpace(me.Handle) ? me.Handle : fallback;
        return (name, string.IsNullOrWhiteSpace(me.AvatarUrl) ? null : me.AvatarUrl.Trim());
    }
}
