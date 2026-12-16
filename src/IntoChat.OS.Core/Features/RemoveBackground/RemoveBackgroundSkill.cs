using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Apps.RemoveBackground;

/// <summary>Canonical descriptor and unified Marketplace <see cref="SkillBundle"/> for the <c>intochat/remove-background</c> skill.</summary>
public static class RemoveBackgroundSkill
{
    public const string SkillId = SkillIdentityMigration.RemoveBackgroundSkillId;
    public const string ScriptId = "remove-background";
    public const string Handle = "@remove-background";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    public static string ReadScriptSource()
    {
        var assembly = typeof(RemoveBackgroundSkill).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(static name => name.EndsWith("remove-background.cs", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Embedded resource 'remove-background.cs' was not found.");

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' could not be opened.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static SkillBundle Build()
    {
        var source = ReadScriptSource();
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        ExperienceBehaviorScript[] scripts = [new(ScriptId, source, sha256)];
        ExperienceFeatureFile[] features =
        [
            new(
                "remove-background.feature",
                """
                Feature: Remove Background Skill
                  Routes @remove-background image cutout requests through IEntityPerception, IDecisionGate, and PhotoCraft MCP.

                  Scenario: Cut out subject from raster image
                    Given a clean DigitalBrain TestOS
                    Then script is valid
                    And script subscribes to "conversation.experience-routed"
                """),
        ];
        string[] requiredContracts = ["ai.perception", "ai.decision-gate", "conversation", "artcraft.studio", "entity.canvas.raster"];
        ExperienceOwnerRule[] rules =
        [
            new(
                "Remove Background Skill",
                "Route image background removal requests to @remove-background powered by PhotoCraft MCP.",
                8),
        ];

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: SkillId,
            title: "Remove Background",
            summary: "One-click AI subject cutout and background removal powered by PhotoCraft MCP.",
            icon: "artcraft:photocraft",
            category: "Skill",
            requiredEntityContracts: requiredContracts,
            heads: [],
            zettels: [],
            rules: [],
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 1.0,
            baselinePassAt1: 0.50,
            offloadRatio: 0.90,
            publisher: "intochat",
            screenAppKeys: null,
            ownerRules: rules);
    }
}
