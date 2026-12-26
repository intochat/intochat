using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Marketplace;

public static class MarketplaceSourceTiers
{
    public const string Local = "local";
    public const string Private = "private";
    public const string Official = "official";
}

[GenerateSerializer, Alias("apps.marketplace-source-descriptor")]
public sealed record MarketplaceSourceDescriptor(
    [property: Id(0)] string SourceId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string Tier,
    [property: Id(3)] string RepositoryUrl,
    [property: Id(4)] bool RequireBddVerification = true,
    [property: Id(5)] bool Enabled = true);

public interface ISoftwareAllowancePolicy
{
    bool ClosedOrgMode { get; }
    bool Allows(string softwareFullName, string version);
}

public sealed record PresetOperatorBundleValidationResult(bool IsValid, string[] Errors);

public static class PresetOperatorBundleValidator
{
    public const int MaxOperatorDepth = 3;

    public static PresetOperatorBundleValidationResult Validate(SoftwareSkillPackage bundle, int operatorDepth = 1)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var errors = new List<string>();
        if (operatorDepth < 1 || operatorDepth > MaxOperatorDepth)
        {
            errors.Add($"Operator nesting depth {operatorDepth} must be between 1 and {MaxOperatorDepth}.");
        }

        if (bundle.Manifest is null || string.IsNullOrWhiteSpace(bundle.Manifest.SkillId))
        {
            errors.Add("Preset bundle must specify a non-empty manifest SkillId.");
        }
        else if (!string.Equals(bundle.Manifest.Category, "Preset", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Preset bundle '{bundle.Manifest.SkillId}' must have Category 'Preset' (found '{bundle.Manifest.Category}').");
        }

        if (bundle.Scripts is not { Length: > 0 })
        {
            errors.Add("Preset bundle must include at least one reactive behavior script.");
        }

        if (bundle.OwnerRules is not { Length: > 0 })
        {
            errors.Add("Preset bundle must include at least one owner rule.");
        }

        return new PresetOperatorBundleValidationResult(errors.Count == 0, [.. errors]);
    }
}
