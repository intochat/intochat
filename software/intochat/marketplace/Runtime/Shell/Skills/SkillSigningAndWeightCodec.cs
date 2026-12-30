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

        var trimmed = rawId.Trim().Replace('\\', '/').Trim('/');
        if (!trimmed.Contains('/', StringComparison.Ordinal))
        {
            return $"intochat/{trimmed.ToLowerInvariant()}";
        }

        var parts = trimmed.Split('/', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2
            ? $"{parts[0].ToLowerInvariant()}/{parts[1].ToLowerInvariant()}"
            : $"intochat/{trimmed.ToLowerInvariant()}";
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
        foreach (var raw in featureText.Split('\n'))
        {
            var trimmed = raw.TrimStart();
            if (trimmed.StartsWith("Scenario:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Scenario Outline:", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }
}
