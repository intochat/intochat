using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.RemoveBackground;

/// <summary>Canonical descriptor and Marketplace bundle for the <c>into-chat/remove-background</c> skill.</summary>
public static class RemoveBackgroundExperience
{
    public const string ExperienceId = "into-chat/remove-background";
    public const string ScriptId = "remove-background";
    public const string Handle = "@remove-background";

    public static string ReadScriptSource()
    {
        var assembly = typeof(RemoveBackgroundExperience).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(static name => name.EndsWith("remove-background.cs", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Embedded resource 'remove-background.cs' was not found.");

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' could not be opened.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static ExperienceBundle ToExperienceBundle()
    {
        var source = ReadScriptSource();
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        ExperienceBehaviorScript[] scripts = [new(ScriptId, source, sha256)];
        string[] requiredContracts = ["ai.perception", "ai.decision-gate", "conversation", "artcraft.studio"];
        ExperienceOwnerRule[] rules =
        [
            new(
                "Remove Background Skill",
                "Route image background removal requests to @remove-background powered by PhotoCraft MCP.",
                8),
        ];

        var manifest = new ExperienceManifest(
            ExperienceId: ExperienceId,
            Publisher: "into-chat",
            Version: "1.0.0",
            Title: "Remove Background",
            Summary: "One-click AI subject cutout and background removal powered by PhotoCraft MCP.",
            Icon: "artcraft:photocraft",
            Category: "Skill",
            ScreenAppKeys: [],
            RequiredContracts: requiredContracts,
            Sha256: string.Empty,
            ScriptCount: scripts.Length,
            FeatureCount: 0,
            OwnerRuleCount: rules.Length,
            IsPublic: true);

        return new ExperienceBundle(manifest, scripts, [], rules)
            .WithComputedDigest();
    }
}
