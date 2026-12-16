using System.IO;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.SoftwareEngineering.Contracts;

namespace IntoChat.SoftwareEngineering;

/// <summary>Declared C# Behavior Script metadata inside the <c>intochat/software-engineering</c> unified Skill Pack.</summary>
public sealed record SoftwareEngineeringBehaviorScript(
    string ScriptId,
    string FileName,
    string Handle,
    string Role,
    string Description)
{
    public string ReadSource() => SoftwareEngineeringSkill.ReadScriptOrFallback(FileName, Handle, Description);

    public string ComputeSha256()
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ReadSource())));
}

/// <summary>Canonical descriptor for the <c>Software Engineering</c> Skill Pack (<c>intochat/software-engineering</c>).</summary>
public sealed record SoftwareEngineeringSkillDescriptor(
    string Id,
    string Title,
    string Version,
    string Description,
    IReadOnlyList<string> ScreenAppKeys,
    IReadOnlyList<string> FeatureFileNames,
    IReadOnlyList<SoftwareEngineeringBehaviorScript> Scripts)
{
    public AppBundle EngineerAppBundle => EngineerScreen.Bundle;

    public IReadOnlyList<ExperienceFeatureFile> ReadFeatureSpecs()
        => [.. FeatureFileNames.Select(static name => new ExperienceFeatureFile(name, SoftwareEngineeringSkill.ReadFeatureOrFallback(name)))];

    public SkillBundle ToSkillBundle()
    {
        var scripts = Scripts
            .Select(static s => new ExperienceBehaviorScript(s.ScriptId, s.ReadSource(), s.ComputeSha256()))
            .ToArray();
        string[] screens = [.. ScreenAppKeys];
        var features = ReadFeatureSpecs().ToArray();
        string[] requiredContracts = [.. SoftwareEngineeringSkill.RequiredContracts];
        ExperienceOwnerRule[] rules = [.. SoftwareEngineeringSkill.OwnerRules];

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: Id,
            title: Title,
            summary: Description,
            icon: EngineerAppBundle.Manifest.Icon ?? "code-2",
            category: "Experience",
            requiredEntityContracts: requiredContracts,
            heads: [],
            zettels: [],
            rules: [],
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 1.0,
            baselinePassAt1: 0.50,
            offloadRatio: 0.50,
            publisher: "intochat",
            screenAppKeys: screens,
            ownerRules: rules);
    }
}

/// <summary>Canonical <c>intochat/software-engineering</c> unified Skill Pack entrypoint and embedded resource loader.</summary>
public static class SoftwareEngineeringSkill
{
    public const string Id = SkillIdentityMigration.SoftwareEngineeringSkillId;
    public const string Title = "Software Engineering";
    public const string Version = "1.0.0";

    public static IReadOnlyList<string> ScreenAppKeys { get; } =
    [
        EngineerScreen.AppName,
    ];

    public static IReadOnlyList<string> FeatureFileNames { get; } =
    [
        "swe-intake.feature",
        "swe-delivery.feature",
        "swe-qa-release.feature",
    ];

    public static IReadOnlyList<string> RequiredContracts { get; } =
    [
        "conversation",
        "ai.memory",
        "ai.llm",
        "ai.work",
        "ai.resonance",
        "workspace.files",
        "relate.graph",
        "linear.team",
        "linear.project",
        "linear.issue",
        "devbox",
        "devbox.roslyn",
        "devbox.aspire",
    ];

    public static IReadOnlyList<ExperienceOwnerRule> OwnerRules { get; } =
    [
        new(
            "Software Engineering Routing & Clean Architecture",
            "Triage small <=2-file fixes to instant delivery; route planned stories through @architect (5 Pillars, Markdraw diagram, disjoint OwnedPaths), @scrum-master (parallel zero-overlap lanes), @developer (Roslyn + <=3 review loops), and @qa (Aspire OTel + Reqnroll gate with [PersonOnly] owner release sign-off).",
            9),
        new(
            "Reuse-Before-Invention (IWork + ISkill + Graph B)",
            "NEVER add bespoke compiled orchestration services or non-signal DTOs; ALWAYS search existing contracts (IWork, IDevBox, IRoslynSolution, ISkill, IGitHubRepo) via Roslyn and Graph B first; track every durable workflow through IWork (ai.work) and orchestrate multi-role delivery via live C# reactive skills (swe/intake, swe/architect, swe/scrum-master, swe/developer, swe/qa-release, github/pr-reviewer), distilling verified lessons back into Graph B (ai.resonance).",
            10),
    ];

    public static IReadOnlyList<SoftwareEngineeringBehaviorScript> Scripts { get; } =
    [
        new(
            "swe/intake",
            "intake.cs",
            "@ino",
            "Intake Router",
            "Triages incoming engineering requests between instant delivery and planned Linear story refinement."),
        new(
            "swe/architect",
            "architect.cs",
            "@architect",
            "Solution Architect",
            "Refines stories into 5 Pillars, Markdraw diagrams, disjoint owned paths, and RelateDB dependency edges."),
        new(
            "swe/scrum-master",
            "scrum-master.cs",
            "@scrum-master",
            "Scrum Master",
            "Schedules unblocked zero-overlap stories across parallel worker lanes and promotes completed milestones."),
        new(
            "swe/developer",
            "developer.cs",
            "@developer",
            "Developer",
            "Implements assigned stories in isolated worktrees with Roslyn verification and up to 3 review loops."),
        new(
            "swe/qa-release",
            "qa-release.cs",
            "@qa",
            "QA & Release Engineer",
            "Verifies release branches via Reqnroll + live Aspire OTel telemetry, gates regressions, and requests owner sign-off."),
    ];

    public static SoftwareEngineeringSkillDescriptor Descriptor { get; } = new(
        Id,
        Title,
        Version,
        "Full behavior-first Software Engineering Skill Pack coordinating @ino intake, @architect 5-Pillar design, @scrum-master scheduling, @developer worktree delivery, and @qa Aspire OTel release gating.",
        ScreenAppKeys,
        FeatureFileNames,
        Scripts);

    private static readonly Lazy<SkillBundle> Cached = new(static () => Descriptor.ToSkillBundle());

    public static SkillBundle Bundle => Cached.Value;

    public static string ReadEmbeddedResource(string fileName)
        => TryReadEmbeddedResource(fileName)
            ?? throw new FileNotFoundException($"Embedded Software Engineering resource '{fileName}' was not found.", fileName);

    public static string? TryReadEmbeddedResource(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        var assembly = typeof(SoftwareEngineeringSkill).Assembly;
        var suffix = "." + fileName.Trim().Replace('/', '.');
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (resourceName is null)
        {
            return null;
        }

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    internal static string ReadScriptOrFallback(string fileName, string handle, string description)
        => TryReadEmbeddedResource(fileName) ?? $$"""
            // {{handle}}: {{description}}
            await Task.CompletedTask;
            """;

    internal static string ReadFeatureOrFallback(string fileName)
    {
        if (TryReadEmbeddedResource(fileName) is { Length: > 0 } embedded)
        {
            return embedded;
        }

        return fileName.ToLowerInvariant() switch
        {
            "swe-intake.feature" => """
                Feature: Software Engineering Intake
                  @ino triages incoming requests into instant delivery or planned story refinement.

                  Scenario: Triage small fix vs planned story
                    Given an engineering request arrives in conversation
                    When the scope is assessed
                    Then <=2-file fixes trigger InstantDeliveryRequested and multi-story work triggers StoryRefinementRequested
                """,
            "swe-delivery.feature" => """
                Feature: Software Engineering Delivery
                  @architect, @scrum-master, and @developer coordinate disjoint worktree delivery.

                  Scenario: Parallel zero-overlap story execution
                    Given @architect refines disjoint OwnedPaths and RelateDB dependencies
                    When @scrum-master dispatches unblocked stories
                    Then @developer verifies build and review loops before opening StoryPrOpened
                """,
            _ => """
                Feature: Software Engineering QA & Release
                  @qa verifies candidate release branches against Reqnroll and live Aspire OTel telemetry.

                  Scenario: Block release on OTel error spans and request owner sign-off when clean
                    Given MilestoneReadyForRelease is published
                    When @qa boots Aspire and runs dotnet test on release/{slug}
                    Then any error OTel span blocks release and files a bug, while 0 error spans emit ReleaseSignOffRequested
                """,
        };
    }
}
