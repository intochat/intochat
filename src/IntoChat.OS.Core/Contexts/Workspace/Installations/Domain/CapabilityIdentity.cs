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
