using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal static class SkillSigningAndWeightCodec
{
    public static string NormalizeSkillId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return string.Empty;
        }

        var trimmed = rawId.Trim().TrimStart('@');
        if (trimmed.StartsWith("exp:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["exp:".Length..].Trim().TrimStart('@');
        }

        return trimmed.ToLowerInvariant() switch
        {
            "creativestudio" or "creative-studio" or "into-chat/creative-studio" or "intochat/creative-studio" => "intochat/creative-studio",
            "removebackground" or "remove-background" or "smart-remove-background" or "into-chat/remove-background" or "intochat/remove-background" or "intochat/smart-remove-background" => "intochat/remove-background",
            "softwareengineering" or "software-engineering" or "into-chat/software-engineering" or "intochat/software-engineering" => "intochat/software-engineering",
            _ => trimmed,
        };
    }

    public static SoftwareSkillPackage SignShippedBundle(SoftwareSkillPackage unsignedBundle)
    {
        var (privateKey32, publicKey32) = SkillBundleSigning.GenerateRandomKeyPair();
        return SignShippedBundle(unsignedBundle, privateKey32, publicKey32);
    }

    public static SoftwareSkillPackage SignShippedBundle(
        SoftwareSkillPackage unsignedBundle,
        ReadOnlySpan<byte> privateKey32,
        ReadOnlySpan<byte> publicKey32)
        => SkillBundleSigning.SignBundle(unsignedBundle, privateKey32, publicKey32);

    public static int CountGherkinScenarios(string? featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText))
        {
            return 0;
        }

        var count = 0;
        foreach (var line in featureText.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("Scenario:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Scenario Outline:", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }
}
