using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Social;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

internal static class WorkspaceOffersHelper
{
    private const string ConversationType = "conversation";

    internal static async Task<string[]> TryReadFriendOfferTokensAsync(SettingsTurn turn)
    {
        try { return [.. (await turn.Offers.List()).Select(ToGrantToken).Distinct(StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IOffers optional."); return []; }
    }

    internal static async Task TryRevokeAllOffersAsync(SettingsTurn turn, string account)
    {
        try { await turn.Offers.RevokeAll(account); }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IOffers.RevokeAll optional."); }
    }

    internal static async Task<Rejected?> ApplyOfferPermissionAsync(
        SettingsTurn turn, BrainId brain, string account, string permission, bool allowed)
    {
        if (!TryResolveOfferTarget(brain, permission, out var resource, out var role, out var matchType))
        {
            return new Rejected("set-friend-permission", ["invalid_permission"], [$"Unsupported permission '{permission}'."]);
        }

        try
        {
            if (allowed)
            {
                await turn.Offers.Offer(resource, account, role);
                return null;
            }

            foreach (var offer in (await turn.Offers.List()).Where(o =>
                string.Equals(o.To, account, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(o.Resource.Type, matchType, StringComparison.Ordinal) || o.Resource == resource)))
            {
                await turn.Offers.Revoke(offer.Resource, offer.To);
            }

            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            return new Rejected("set-friend-permission", ["offer_refused"], [ex.Message]);
        }
    }

    private static bool TryResolveOfferTarget(BrainId brain, string permission, out NeuronId resource, out Role role, out string matchType)
    {
        switch (permission)
        {
            case "files.read":
                resource = FileSharesDefaults.Id(brain.Value);
                role = Role.Viewer;
                matchType = FileSharesDefaults.TypeName;
                return true;
            case "rooms.edit":
                resource = new NeuronId(brain, ConversationType, "default");
                role = Role.Editor;
                matchType = ConversationType;
                return true;
            default:
                if (NeuronId.TryParse(permission, out var parsed) && parsed.Brain == brain)
                {
                    resource = parsed;
                    role = Role.Viewer;
                    matchType = parsed.Type;
                    return true;
                }

                resource = default;
                role = default;
                matchType = string.Empty;
                return false;
        }
    }

    private static string ToGrantToken(Offer offer) => offer.Resource.Type switch
    {
        FileSharesDefaults.TypeName => $"{offer.To}:files.read",
        ConversationType => $"{offer.To}:rooms.edit",
        _ => $"{offer.To}:{offer.Resource.Type}/{offer.Resource.Key}:{offer.Role.ToString().ToLowerInvariant()}",
    };
}
