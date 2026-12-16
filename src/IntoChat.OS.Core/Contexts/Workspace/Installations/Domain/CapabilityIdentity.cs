using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Apps.Installations;

/// <summary>What a capability is for: a compiled UI app, a sandbox package, an experience bundle, or a reactive skill.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CapabilityKind>))]
[GenerateSerializer, Alias("installations.capability-kind")]
public enum CapabilityKind
{
    App = 0,
    Package = 1,
    Experience = 2,
    Skill = 3,
}

/// <summary>
/// The stable identity of an installable capability: the publisher that owns it and the slug under that publisher.
/// Case-insensitive; "acct-alice/my-exp" and "@alice/My-Exp" resolve to the same capability.
/// </summary>
[GenerateSerializer, Alias("installations.capability-ref")]
public readonly record struct CapabilityRef
{
    [JsonConstructor]
    public CapabilityRef(string publisher, string slug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        Publisher = NormalizePart(publisher, trimAt: true);
        Slug = NormalizePart(slug, trimAt: true);
    }

    [Id(0)] public string Publisher { get; }

    [Id(1)] public string Slug { get; }

    /// <summary>Parses "publisher/slug"; a missing slug falls back to the publisher.</summary>
    public static CapabilityRef Parse(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var trimmed = text.Trim().TrimStart('@');
        var slash = trimmed.IndexOf('/');
        return slash > 0
            ? new CapabilityRef(trimmed[..slash], trimmed[(slash + 1)..])
            : new CapabilityRef(trimmed, trimmed);
    }

    /// <summary>The equality key: lowercased "publisher/slug".</summary>
    public string Key => $"{Publisher}/{Slug}";

    public override string ToString() => Key;

    private static string NormalizePart(string raw, bool trimAt)
    {
        var value = raw.Trim();
        if (trimAt)
        {
            value = value.TrimStart('@');
        }

        var lower = value.ToLowerInvariant();
        if (lower.Length == 0)
        {
            throw new ArgumentException("A capability id part cannot be empty.");
        }

        return lower;
    }
}

/// <summary>
/// Everything an install must consent to, independent of the capability's kind. Requirements are a need, never a grant:
/// <see cref="RequiredContracts"/> stays display/consent metadata only and never becomes authority.
/// </summary>
[GenerateSerializer, Alias("installations.capability-requirements")]
public sealed record CapabilityRequirements(
    [property: Id(0)] string[] Capabilities,
    [property: Id(1)] string[] SemanticTypes,
    [property: Id(2)] string[] Connectors,
    [property: Id(3)] string[] Secrets,
    [property: Id(4)] string[] RequiredContracts,
    [property: Id(5)] string[] ScreenAppKeys)
{
    public static CapabilityRequirements Empty { get; } = new([], [], [], [], [], []);

    public static CapabilityRequirements Of(AppManifest? manifest, string[]? requiredContracts = null, string[]? screenAppKeys = null)
    {
        var requires = manifest?.Requires;
        return new CapabilityRequirements(
            requires?.Capabilities ?? [],
            requires?.SemanticTypes ?? [],
            requires?.Connectors ?? [],
            requires?.Secrets ?? [],
            requiredContracts ?? [],
            screenAppKeys ?? []);
    }

    public static CapabilityRequirements Of(AppRequirements? requires)
        => new(
            requires?.Capabilities ?? [],
            requires?.SemanticTypes ?? [],
            requires?.Connectors ?? [],
            requires?.Secrets ?? [],
            [],
            []);

    public AppRequirements ToAppRequirements()
        => new(SemanticTypes, Connectors, Secrets, Capabilities);

    /// <summary>The digest the person accepts: the requirements' own consent digest, extended with experience contracts.</summary>
    public string Digest()
    {
        var baseDigest = AppConsent.Of(ToAppRequirements());
        if (RequiredContracts.Length == 0 && ScreenAppKeys.Length == 0)
        {
            return baseDigest;
        }

        var text = baseDigest
            + "\nr:" + string.Join(",", RequiredContracts.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            + "\ns:" + string.Join(",", ScreenAppKeys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    public bool IsEmpty => Capabilities.Length + SemanticTypes.Length + Connectors.Length + Secrets.Length == 0;

    /// <summary>The requirements in <paramref name="next"/> that <paramref name="current"/> did not already ask for.</summary>
    public static CapabilityRequirements Added(CapabilityRequirements? current, CapabilityRequirements next)
    {
        var from = current ?? Empty;
        static string[] Except(string[]? to, string[]? fromList)
            => [.. (to ?? []).Except(fromList ?? [], StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        return new CapabilityRequirements(
            Except(next.Capabilities, from.Capabilities),
            Except(next.SemanticTypes, from.SemanticTypes),
            Except(next.Connectors, from.Connectors),
            Except(next.Secrets, from.Secrets),
            Except(next.RequiredContracts, from.RequiredContracts),
            Except(next.ScreenAppKeys, from.ScreenAppKeys));
    }

    public bool SameAs(CapabilityRequirements? other)
    {
        var o = other ?? Empty;
        return Capabilities.Order(StringComparer.Ordinal).SequenceEqual(o.Capabilities.Order(StringComparer.Ordinal))
            && SemanticTypes.Order(StringComparer.Ordinal).SequenceEqual(o.SemanticTypes.Order(StringComparer.Ordinal))
            && Connectors.Order(StringComparer.Ordinal).SequenceEqual(o.Connectors.Order(StringComparer.Ordinal))
            && Secrets.Order(StringComparer.Ordinal).SequenceEqual(o.Secrets.Order(StringComparer.Ordinal))
            && RequiredContracts.Order(StringComparer.Ordinal).SequenceEqual(o.RequiredContracts.Order(StringComparer.Ordinal))
            && ScreenAppKeys.Order(StringComparer.Ordinal).SequenceEqual(o.ScreenAppKeys.Order(StringComparer.Ordinal));
    }
}

/// <summary>
/// Canonicalizes legacy experience identifiers (<c>CreativeStudio</c>, <c>into-chat/*</c>, <c>exp:*</c>, etc.)
/// into unified <see cref="SkillBundle"/> identifiers on load/query and normalizes duplicates on write.
/// </summary>
internal static class SkillIdentityMigration
{
    public const string CreativeStudioSkillId = "intochat/creative-studio";
    public const string RemoveBackgroundSkillId = "intochat/remove-background";
    public const string SoftwareEngineeringSkillId = "intochat/software-engineering";

    public static bool TryMigrateLegacyId(string? rawId, out string canonicalSkillId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            canonicalSkillId = string.Empty;
            return false;
        }

        var trimmed = rawId.Trim().TrimStart('@');
        var hadExpPrefix = false;
        if (trimmed.StartsWith("exp:", StringComparison.OrdinalIgnoreCase))
        {
            hadExpPrefix = true;
            trimmed = trimmed["exp:".Length..].Trim().TrimStart('@');
        }

        // CapabilityRef.Parse("SingleToken") duplicates the token as "token/token" (and "exp:token/exp:token").
        var slash = trimmed.IndexOf('/');
        if (slash > 0)
        {
            var left = trimmed[..slash].Trim();
            var right = trimmed[(slash + 1)..].Trim().TrimStart('@');
            if (right.StartsWith("exp:", StringComparison.OrdinalIgnoreCase))
            {
                hadExpPrefix = true;
                right = right["exp:".Length..].Trim().TrimStart('@');
            }

            if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            {
                trimmed = left;
            }
            else if (hadExpPrefix)
            {
                trimmed = $"{left}/{right}";
            }
        }

        var mapped = trimmed.ToLowerInvariant() switch
        {
            "creativestudio" or "creative-studio" or "into-chat/creative-studio" or "intochat/creative-studio" => CreativeStudioSkillId,
            "removebackground" or "remove-background" or "into-chat/remove-background" or "intochat/remove-background" => RemoveBackgroundSkillId,
            "softwareengineering" or "software-engineering" or "into-chat/software-engineering" or "intochat/software-engineering" => SoftwareEngineeringSkillId,
            _ => null,
        };

        if (mapped is not null)
        {
            canonicalSkillId = mapped;
            return !string.Equals(rawId.Trim(), mapped, StringComparison.Ordinal);
        }

        if (hadExpPrefix && !string.IsNullOrWhiteSpace(trimmed))
        {
            canonicalSkillId = CapabilityRef.Parse(trimmed).Key;
            return true;
        }

        canonicalSkillId = rawId.Trim();
        return false;
    }

    public static string NormalizeId(string? rawId)
    {
        _ = TryMigrateLegacyId(rawId, out var canonical);
        return canonical;
    }

    public static CapabilityRef NormalizeRef(CapabilityRef id)
        => TryMigrateLegacyId(id.Key, out var canonical) ? CapabilityRef.Parse(canonical) : id;

    public static bool IsShippedCapabilityPack(string? rawId)
        => NormalizeId(rawId) is CreativeStudioSkillId or RemoveBackgroundSkillId or SoftwareEngineeringSkillId;
}
