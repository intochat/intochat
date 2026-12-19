using System.Security.Cryptography;
using System.Text;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Apps.RemoveBackground;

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

    private const string DefaultFeatureSpec = """
        Feature: Remove Background Skill
          Routes @remove-background image cutout requests through IEntityPerception, IDecisionGate, and PhotoCraft MCP.

          Scenario: Cut out subject from raster image
            Given a clean DigitalBrain TestOS
            Then script is valid
            And script subscribes to "conversation.experience-routed"
        """;

    private static SkillBundle Build()
    {
        var source = ReadScriptSource();
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        ExperienceBehaviorScript[] scripts = [new(ScriptId, source, sha256)];
        ExperienceFeatureFile[] features = [new("remove-background.feature", DefaultFeatureSpec)];
        string[] requiredContracts = ["ai.perception", "ai.decision-gate", "conversation", "artcraft.studio", "entity.canvas.raster"];
        ExperienceOwnerRule[] rules = [new("Remove Background Skill", "Route image background removal requests to @remove-background powered by PhotoCraft MCP.", 8)];
        return StudioSkillBundleBuilder.FinalizeSignedBundle(
            SkillId, "Remove Background", "One-click AI subject cutout and background removal powered by PhotoCraft MCP.",
            "artcraft:photocraft", "Skill", requiredContracts, scripts, features, 1.0, 0.50, 0.90, "intochat", null, rules);
    }
}
