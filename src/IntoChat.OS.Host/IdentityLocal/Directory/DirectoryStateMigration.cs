using DigitalBrain.Capabilities.Identity;

namespace DigitalBrain.Identity.Local.Directory;

public static class DirectoryStateMigration
{
    public static bool TryMigrate(DirectoryState state, out DirectoryState migrated)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Brains.Any(static b => b.Members is not null || b.Grants is not null || b.OwnerProvisioned is not null))
        {
            migrated = state;
            return false;
        }

        var members = new List<Member>(state.Members);
        var seenMembers = state.Members.Select(static m => (m.BrainId, m.PrincipalId)).ToHashSet();
        var grants = new List<Grant>(state.Grants);
        var seenGrantIds = state.Grants.Where(static g => !string.IsNullOrEmpty(g.Id)).Select(static g => g.Id).ToHashSet(StringComparer.Ordinal);
        var cleanedBrains = new BrainRow[state.Brains.Length];
        for (var i = 0; i < state.Brains.Length; i++)
        {
            var brain = state.Brains[i];
            var fallbackAccountId = LiftMembers(brain, members, seenMembers);
            LiftGrants(brain, grants, seenGrantIds);
            cleanedBrains[i] = new BrainRow { BrainId = brain.BrainId, AccountId = !string.IsNullOrEmpty(brain.AccountId) ? brain.AccountId : (fallbackAccountId ?? ""), Kind = brain.Kind };
        }
        migrated = state with { Brains = cleanedBrains, Members = [.. members], Grants = [.. grants] };
        return true;
    }

    private static string? LiftMembers(BrainRow brain, List<Member> members, HashSet<(string BrainId, string PrincipalId)> seenMembers)
    {
        if (brain.Members is not { Length: > 0 }) { return null; }
        string? fallbackAccountId = null;
        foreach (var member in brain.Members)
        {
            var normalized = string.IsNullOrEmpty(member.BrainId) ? member with { BrainId = brain.BrainId } : member;
            if (normalized.Role == MemberRole.Owner && !string.IsNullOrEmpty(normalized.AccountId)) { fallbackAccountId ??= normalized.AccountId; }
            if (seenMembers.Add((normalized.BrainId, normalized.PrincipalId))) { members.Add(normalized); }
        }
        return fallbackAccountId;
    }

    private static void LiftGrants(BrainRow brain, List<Grant> grants, HashSet<string> seenGrantIds)
    {
        if (brain.Grants is not { Length: > 0 }) { return; }
        foreach (var grant in brain.Grants)
        {
            var normalized = string.IsNullOrEmpty(grant.WorkspaceId) ? grant with { WorkspaceId = brain.BrainId } : grant;
            if (!string.IsNullOrEmpty(normalized.Id) && !seenGrantIds.Add(normalized.Id)) { continue; }
            grants.Add(normalized);
        }
    }
}
