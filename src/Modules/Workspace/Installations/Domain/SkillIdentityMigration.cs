namespace IntoChat.OS.Modules.Apps.Installations;

internal static class SkillIdentityMigration
{
    public const string CreativeStudioSkillId = "intochat/creative-studio";
    public const string RemoveBackgroundSkillId = "intochat/remove-background";
    public const string SoftwareEngineeringSkillId = "intochat/software-engineering";

    public static bool TryMigrateLegacyId(string? rawId, out string canonicalSkillId)
    {
        if (string.IsNullOrWhiteSpace(rawId)) { canonicalSkillId = string.Empty; return false; }
        var trimmed = StripExpPrefix(rawId.Trim().TrimStart('@'), out var hadExpPrefix);
        trimmed = CollapseDuplicatedSlug(trimmed, ref hadExpPrefix);
        var mapped = trimmed.ToLowerInvariant() switch
        {
            "creativestudio" or "creative-studio" or "into-chat/creative-studio" or "intochat/creative-studio" => CreativeStudioSkillId,
            "removebackground" or "remove-background" or "smartremovebackground" or "smart-remove-background" or "into-chat/remove-background" or "intochat/remove-background" or "into-chat/smart-remove-background" or "intochat/smart-remove-background" => RemoveBackgroundSkillId,
            "softwareengineering" or "software-engineering" or "into-chat/software-engineering" or "intochat/software-engineering" => SoftwareEngineeringSkillId,
            _ => null,
        };
        if (mapped is not null) { canonicalSkillId = mapped; return !string.Equals(rawId.Trim(), mapped, StringComparison.Ordinal); }
        if (hadExpPrefix && !string.IsNullOrWhiteSpace(trimmed)) { canonicalSkillId = CapabilityRef.Parse(trimmed).Key; return true; }
        canonicalSkillId = rawId.Trim();
        return false;
    }

    public static string NormalizeId(string? rawId) { _ = TryMigrateLegacyId(rawId, out var canonical); return canonical; }
    public static CapabilityRef NormalizeRef(CapabilityRef id) => TryMigrateLegacyId(id.Key, out var canonical) ? CapabilityRef.Parse(canonical) : id;
    public static bool IsShippedCapabilityPack(string? rawId) => NormalizeId(rawId) is CreativeStudioSkillId or RemoveBackgroundSkillId or SoftwareEngineeringSkillId;

    private static string StripExpPrefix(string value, out bool hadExpPrefix)
    {
        hadExpPrefix = value.StartsWith("exp:", StringComparison.OrdinalIgnoreCase);
        return hadExpPrefix ? value["exp:".Length..].Trim().TrimStart('@') : value;
    }

    private static string CollapseDuplicatedSlug(string trimmed, ref bool hadExpPrefix)
    {
        var slash = trimmed.IndexOf('/');
        if (slash <= 0) { return trimmed; }
        var left = trimmed[..slash].Trim();
        var right = StripExpPrefix(trimmed[(slash + 1)..].Trim().TrimStart('@'), out var rightExp);
        if (rightExp) { hadExpPrefix = true; }
        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase)) { return left; }
        return hadExpPrefix ? $"{left}/{right}" : trimmed;
    }
}
