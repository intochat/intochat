using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Rules;
using Microsoft.Extensions.Logging;

namespace IntoChat.Apps.Settings.Sections;

internal static class WorkspaceOffersHelper
{
    private const string ConversationType = "conversation";

    internal static async Task<string[]> TryReadFriendOfferTokensAsync(SettingsTurn turn)
    {
        if (turn.ResourceGrants is null || turn.BrainId is not { } brain) { return []; }
        try { return [.. (await turn.ResourceGrants.ListAsync(brain)).Select(ToGrantToken).Distinct(StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IResourceGrantStore optional."); return []; }
    }

    internal static async Task TryRevokeAllOffersAsync(SettingsTurn turn, string account)
    {
        if (turn.ResourceGrants is null || turn.BrainId is not { } brain) { return; }
        try { await turn.ResourceGrants.RevokeAllForGranteeAsync(brain, new AccountId(account)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IResourceGrantStore.RevokeAll optional."); }
    }

    internal static async Task<Rejected?> ApplyOfferPermissionAsync(
        SettingsTurn turn, BrainId brain, string account, string permission, bool allowed)
    {
        if (turn.ResourceGrants is null) { return null; }
        if (!TryResolveOfferTarget(brain, permission, out var resource, out var role, out var matchType))
        {
            return new Rejected("set-friend-permission", ["invalid_permission"], [$"Unsupported permission '{permission}'."]);
        }

        try
        {
            var grantee = new AccountId(account);
            if (allowed)
            {
                await turn.ResourceGrants.GrantAsync(new ResourceGrant(brain, resource, grantee, role, turn.Time.GetUtcNow()));
                return null;
            }

            foreach (var grant in (await turn.ResourceGrants.ListAsync(brain)).Where(g =>
                string.Equals(g.Grantee.Value, account, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(g.Resource.Type, matchType, StringComparison.Ordinal) || g.Resource == resource)))
            {
                await turn.ResourceGrants.RevokeAsync(brain, grant.Resource, grant.Grantee);
            }

            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            return new Rejected("set-friend-permission", ["offer_refused"], [ex.Message]);
        }
    }

    private static bool TryResolveOfferTarget(BrainId brain, string permission, out NeuronId resource, out AccessRole role, out string matchType)
    {
        switch (permission)
        {
            case "files.read":
                resource = FileSharesDefaults.Id(brain.Value);
                role = AccessRole.Viewer;
                matchType = FileSharesDefaults.TypeName;
                return true;
            case "rooms.edit":
                resource = new NeuronId(brain, ConversationType, "default");
                role = AccessRole.Editor;
                matchType = ConversationType;
                return true;
            default:
                if (NeuronId.TryParse(permission, out var parsed) && parsed.Brain == brain)
                {
                    resource = parsed;
                    role = AccessRole.Viewer;
                    matchType = parsed.Type;
                    return true;
                }

                resource = default;
                role = default;
                matchType = string.Empty;
                return false;
        }
    }

    private static string ToGrantToken(ResourceGrant grant) => grant.Resource.Type switch
    {
        FileSharesDefaults.TypeName => $"{grant.Grantee.Value}:files.read",
        ConversationType => $"{grant.Grantee.Value}:rooms.edit",
        _ => $"{grant.Grantee.Value}:{grant.Resource.Type}/{grant.Resource.Key}:{grant.Role.ToString().ToLowerInvariant()}",
    };
}
