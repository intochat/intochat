using DigitalBrain.UI;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Tests.Unit.Marketplace;

public sealed class MarketplaceViewRendererFacts
{
    private static MarketplaceAppState SampleState(string category = "all", string tab = "all", string search = "") =>
        new(
            Tab: tab,
            Category: category,
            SearchQuery: search,
            Experiences:
            [
                new ExperienceManifest(
                    ExperienceId: "alice/standup-digest",
                    Publisher: "alice",
                    Version: "1.0.0",
                    Title: "Standup Digest",
                    Summary: "Daily standup summaries",
                    Icon: "sparkles",
                    Category: "Productivity",
                    ScreenAppKeys: [],
                    RequiredContracts: [],
                    Sha256: "abc123",
                    ScriptCount: 1,
                    FeatureCount: 1,
                    OwnerRuleCount: 0),
                new ExperienceManifest(
                    ExperienceId: "bob/issue-triager",
                    Publisher: "bob",
                    Version: "1.0.0",
                    Title: "Issue Triager",
                    Summary: "Triages GitHub issues",
                    Icon: "git-branch",
                    Category: "Developer",
                    ScreenAppKeys: [],
                    RequiredContracts: [],
                    Sha256: "def456",
                    ScriptCount: 1,
                    FeatureCount: 1,
                    OwnerRuleCount: 0),
            ],
            Apps:
            [
                new GalleryEntry(
                    Group: "others",
                    Publisher: "alice",
                    Name: "tasks",
                    Title: "Tasks App",
                    Description: "Track tasks",
                    Icon: "check",
                    Installed: false,
                    UpdateAvailable: false,
                    InstalledName: null,
                    Kind: "app"),
                new GalleryEntry(
                    Group: "others",
                    Publisher: "bob",
                    Name: "sprint-planner",
                    Title: "Sprint Planner",
                    Description: "Plan sprints",
                    Icon: "calendar",
                    Installed: false,
                    UpdateAvailable: false,
                    InstalledName: null,
                    Kind: "Productivity"),
                new GalleryEntry(
                    Group: "others",
                    Publisher: "",
                    Name: "gmail",
                    Title: "Gmail",
                    Description: "Email connector",
                    Icon: "mail",
                    Installed: false,
                    UpdateAvailable: false,
                    InstalledName: null,
                    Kind: "connection",
                    ConnectorId: "gmail"),
            ]);

    [Fact]
    public void Render_OmitsRetiredCategoryPills_AndFiltersBothExperiencesAndAppsByCategory()
    {
        var allNode = MarketplaceViewRenderer.Render(SampleState(category: "all"));
        var buttonKeys = AllNodes(allNode)
            .OfType<Button>()
            .Select(b => b.Key)
            .Where(static k => !string.IsNullOrEmpty(k))
            .ToArray();

        Assert.DoesNotContain(buttonKeys, static k => k!.StartsWith("marketplace:cat:", StringComparison.Ordinal));
        Assert.Contains("marketplace:tab:all", buttonKeys);
        Assert.Contains("marketplace:tab:experiences", buttonKeys);
        Assert.Contains("marketplace:tab:apps", buttonKeys);

        var allRows = RowKeys(allNode);
        Assert.Contains("marketplace:exp:alice/standup-digest", allRows);
        Assert.Contains("marketplace:exp:bob/issue-triager", allRows);
        Assert.Contains("marketplace:app:alice/tasks", allRows);
        Assert.Contains("marketplace:app:bob/sprint-planner", allRows);
        Assert.DoesNotContain("marketplace:app:/gmail", allRows);

        // Selecting "Productivity" matches both the Productivity Experience and the Productivity App.
        var productivityRows = RowKeys(MarketplaceViewRenderer.Render(SampleState(category: "Productivity")));
        Assert.Contains("marketplace:exp:alice/standup-digest", productivityRows);
        Assert.DoesNotContain("marketplace:exp:bob/issue-triager", productivityRows);
        Assert.Contains("marketplace:app:bob/sprint-planner", productivityRows);
        Assert.DoesNotContain("marketplace:app:alice/tasks", productivityRows);

        // Selecting "Apps" (mapped from Kind == "app") keeps Kind == "app" entries visible.
        var appsCategoryRows = RowKeys(MarketplaceViewRenderer.Render(SampleState(category: "Apps")));
        Assert.DoesNotContain("marketplace:exp:alice/standup-digest", appsCategoryRows);
        Assert.DoesNotContain("marketplace:exp:bob/issue-triager", appsCategoryRows);
        Assert.Contains("marketplace:app:alice/tasks", appsCategoryRows);
        Assert.DoesNotContain("marketplace:app:bob/sprint-planner", appsCategoryRows);

        // Direct Kind match ("app") also filters cleanly alongside search query.
        var appKindRows = RowKeys(MarketplaceViewRenderer.Render(SampleState(category: "app", search: "Tasks")));
        Assert.Equal(["marketplace:app:alice/tasks"], appKindRows);
    }

    [Fact]
    public void Render_ExperienceDetail_ShowsSingleSelectedFileInsteadOfStackedCodeWall()
    {
        var bundle = new ExperienceBundle(
            Manifest: new ExperienceManifest(
                ExperienceId: "into-chat/software-engineering",
                Publisher: "into-chat",
                Version: "1.0.0",
                Title: "Software Engineering",
                Summary: "Autonomous SWE skills",
                Icon: "code-2",
                Category: "Experience",
                ScreenAppKeys: ["engineer"],
                RequiredContracts: ["IWork"],
                Sha256: "abcdef0123456789",
                ScriptCount: 2,
                FeatureCount: 2,
                OwnerRuleCount: 0),
            Scripts:
            [
                new ExperienceBehaviorScript("swe/intake", "// intake script", "111"),
                new ExperienceBehaviorScript("swe/architect", "// architect script", "222"),
            ],
            FeatureFiles:
            [
                new ExperienceFeatureFile("swe-intake.feature", "Feature: Intake"),
                new ExperienceFeatureFile("swe-delivery.feature", "Feature: Delivery"),
            ],
            OwnerRules: []);

        // Collapsed by default: consumer sees clean App Store detail view without raw source code.
        var collapsedRender = MarketplaceViewRenderer.Render(SampleState() with
        {
            SelectedKind = "experience",
            SelectedId = bundle.Manifest.ExperienceId,
            SelectedExperience = bundle,
            ShowVerificationDrawer = false,
        });
        Assert.DoesNotContain(AllNodes(collapsedRender).OfType<Surface>(), static s => s.Kind.StartsWith("code:", StringComparison.Ordinal));

        // Expanded Developer Details & Source: shows single selected file instead of stacked code wall.
        var defaultRender = MarketplaceViewRenderer.Render(SampleState() with
        {
            SelectedKind = "experience",
            SelectedId = bundle.Manifest.ExperienceId,
            SelectedExperience = bundle,
            ShowVerificationDrawer = true,
        });
        var defaultBlocks = AllNodes(defaultRender).OfType<Surface>().Where(static s => s.Kind.StartsWith("code:", StringComparison.Ordinal)).ToArray();
        var singleDefault = Assert.Single(defaultBlocks);
        Assert.Equal("intake.cs", singleDefault.Title);

        var featureRender = MarketplaceViewRenderer.Render(SampleState() with
        {
            SelectedKind = "experience",
            SelectedId = bundle.Manifest.ExperienceId,
            SelectedExperience = bundle,
            SelectedFile = "feature:swe-delivery.feature",
            ShowVerificationDrawer = true,
        });
        var featureBlocks = AllNodes(featureRender).OfType<Surface>().Where(static s => s.Kind.StartsWith("code:", StringComparison.Ordinal)).ToArray();
        var singleFeature = Assert.Single(featureBlocks);
        Assert.Equal("swe-delivery.feature", singleFeature.Title);
    }

    [Fact]
    public void Render_DeduplicatesDuplicateSkillsExperiencesAndApps_AndReportsExactMicroModelCount()
    {
        var guardian = IntoChat.OS.Apps.Skills.CodebaseGuardianSkill.Bundle.Manifest;
        var architect = IntoChat.OS.Apps.Skills.SeniorCSharpDddArchitectSkill.Bundle.Manifest;
        var removeBg = IntoChat.OS.Apps.Skills.SmartRemoveBackgroundSkill.Bundle.Manifest;
        var zettel = IntoChat.OS.Apps.Skills.MeetingZettelkastenSkill.Bundle.Manifest;
        var sales = IntoChat.OS.Apps.Skills.SalesIcpQualifierSkill.Bundle.Manifest;
        var creativeStudio = IntoChat.CreativeStudio.CreativeStudioSkill.Bundle.Manifest;
        var removeBgPack = IntoChat.OS.Apps.RemoveBackground.RemoveBackgroundSkill.Bundle.Manifest;
        var swePack = IntoChat.SoftwareEngineering.SoftwareEngineeringSkill.Bundle.Manifest;

        var duplicateSkills = new SkillManifest[]
        {
            guardian,
            guardian with { SkillId = "IntoChat/Codebase-Guardian" },
            architect,
            architect,
            removeBg,
            zettel,
            sales,
            creativeStudio,
            creativeStudio with { SkillId = "into-chat/creative-studio" },
            removeBgPack,
            swePack,
            swePack with { SkillId = "SoftwareEngineering" },
        };

        var baseSample = SampleState();
        var duplicateExperiences = new ExperienceManifest[]
        {
            baseSample.Experiences![0],
            baseSample.Experiences[0] with { ExperienceId = "Alice/Standup-Digest" },
            baseSample.Experiences[1],
        };

        var duplicateApps = new GalleryEntry[]
        {
            baseSample.Apps![0],
            baseSample.Apps[0] with { Publisher = "ALICE", Name = "Tasks" },
            baseSample.Apps[1],
        };

        var state = baseSample with
        {
            Skills = duplicateSkills,
            Experiences = duplicateExperiences,
            Apps = duplicateApps,
        };

        // 1. Fallback VStack mode emits strictly unique NavItem keys and exact Micro-Models count (5, not 7 or 8).
        var rendered = MarketplaceViewRenderer.Render(state);
        var rows = RowKeys(rendered);
        Assert.Equal(rows.Length, rows.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(8, rows.Count(static k => k.StartsWith("marketplace:skill:", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(2, rows.Count(static k => k.StartsWith("marketplace:exp:", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(2, rows.Count(static k => k.StartsWith("marketplace:app:", StringComparison.OrdinalIgnoreCase)));

        var microModelsPill = AllNodes(rendered)
            .OfType<Button>()
            .Single(static b => b.Key == "marketplace:tab:skills");
        Assert.Equal("Micro-Models (5)", microModelsPill.Label);

        var skillsPill = AllNodes(rendered)
            .OfType<Button>()
            .Single(static b => b.Key == "marketplace:tab:experiences");
        Assert.Equal("Skills (5)", skillsPill.Label);

        // 2. ScreenControlKit uiList mode captures ListBoxProps with strictly unique ListBoxItem.Id values and Badge "5".
        ListBoxProps? capturedListBox = null;
        TabStripProps? capturedTabs = null;
        var kit = new IntoChat.OS.Modules.UI.Controls.ScreenControlKit((_, key, props) =>
        {
            if (key == "marketplace:catalog" && props is ListBoxProps lb)
            {
                capturedListBox = lb;
            }
            else if (key == "marketplace:tabs" && props is TabStripProps ts)
            {
                capturedTabs = ts;
            }

            return new NeuronRef("control.mock", key);
        });

        _ = MarketplaceViewRenderer.Render(state, kit);
        Assert.NotNull(capturedListBox);
        Assert.NotNull(capturedTabs);

        var listBoxIds = capturedListBox!.Items.Select(static i => i.Id).ToArray();
        Assert.Equal(listBoxIds.Length, listBoxIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(8, listBoxIds.Count(static id => id.StartsWith("marketplace:skill:", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("5", capturedTabs!.Items.Single(static t => t.Id == "skills").Badge);
        Assert.Equal("5", capturedTabs!.Items.Single(static t => t.Id == "experiences").Badge);
    }

    [Fact]
    public void Render_DeduplicatesWhitespaceAndMixedCaseSkillAndExperienceCollisions_InBothUiListAndFallbackModes()
    {
        var guardian = IntoChat.OS.Apps.Skills.CodebaseGuardianSkill.Bundle.Manifest;
        var baseSample = SampleState();

        var state = baseSample with
        {
            Skills =
            [
                guardian with { SkillId = "  intochat/Codebase-Guardian  " },
                guardian with { SkillId = "intochat/codebase-guardian" },
                guardian with { SkillId = "exp:intochat/Codebase-Guardian" },
                IntoChat.CreativeStudio.CreativeStudioSkill.Bundle.Manifest with { SkillId = "  exp:CreativeStudio  " },
                IntoChat.CreativeStudio.CreativeStudioSkill.Bundle.Manifest with { SkillId = "CREATIVE-STUDIO" },
            ],
            Experiences =
            [
                baseSample.Experiences![0] with { ExperienceId = "  Alice/Standup-Digest  " },
                baseSample.Experiences[0] with { ExperienceId = "exp:alice/standup-digest" },
                baseSample.Experiences[1],
            ],
            InstalledExperiences =
            [
                new InstalledExperienceRecord(
                    ExperienceId: "alice/standup-digest",
                    Publisher: "alice",
                    Version: "1.0.0",
                    Title: "Standup Digest",
                    Sha256: "abc123",
                    MountedScripts: [],
                    ActivatedScreens: [],
                    SeededRuleIds: [],
                    InstalledAt: DateTimeOffset.UtcNow),
            ],
        };

        var fallbackRendered = MarketplaceViewRenderer.Render(state);
        var fallbackRows = RowKeys(fallbackRendered);
        Assert.Equal(fallbackRows.Length, fallbackRows.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Single(fallbackRows, static k => k.Equals("marketplace:skill:intochat/codebase-guardian", StringComparison.OrdinalIgnoreCase));
        Assert.Single(fallbackRows, static k => k.Equals("marketplace:skill:intochat/creative-studio", StringComparison.OrdinalIgnoreCase));
        Assert.Single(fallbackRows, static k => k.Equals("marketplace:exp:alice/standup-digest", StringComparison.OrdinalIgnoreCase));
        var standupItem = AllNodes(fallbackRendered).OfType<NavItemNode>().Single(static n => n.Key.Contains("standup-digest", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Installed", standupItem.Badge);

        ListBoxProps? capturedListBox = null;
        TabStripProps? capturedTabs = null;
        var kit = new IntoChat.OS.Modules.UI.Controls.ScreenControlKit((_, key, props) =>
        {
            if (key == "marketplace:catalog" && props is ListBoxProps lb)
            {
                capturedListBox = lb;
            }
            else if (key == "marketplace:tabs" && props is TabStripProps ts)
            {
                capturedTabs = ts;
            }

            return new NeuronRef("control.mock", key);
        });

        _ = MarketplaceViewRenderer.Render(state, kit);
        Assert.NotNull(capturedListBox);
        var listBoxIds = capturedListBox!.Items.Select(static i => i.Id).ToArray();
        Assert.Equal(listBoxIds.Length, listBoxIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Single(listBoxIds, static id => id.Equals("marketplace:skill:intochat/codebase-guardian", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("1", capturedTabs!.Items.Single(static t => t.Id == "skills").Badge);
    }

    [Fact]
    public void Render_SkillDetail_RendersUnifiedCapabilityPackWithEvalCertificateScriptsFeaturesAndOwnerRules()
    {
        var bundle = IntoChat.CreativeStudio.CreativeStudioSkill.Bundle;
        // Default collapsed consumer view: clean Apple App Store detail without raw source code or EvalCertificate.
        var collapsedRendered = MarketplaceViewRenderer.Render(SampleState() with
        {
            SelectedKind = "skill",
            SelectedId = bundle.Manifest.SkillId,
            SelectedSkill = bundle,
            BoundEntities = ["ai.llm", "conversation"],
            MissingEntities = [],
            ShowVerificationDrawer = false,
        });

        var collapsedText = string.Join('\n', AllNodes(collapsedRendered).Select(static n => n.ToString() ?? string.Empty));
        Assert.Contains("Creative Studio", collapsedText, StringComparison.Ordinal);
        Assert.Contains("What it does", collapsedText, StringComparison.Ordinal);
        Assert.Contains("Install", collapsedText, StringComparison.Ordinal);
        Assert.Contains("Developer Details & Source", collapsedText, StringComparison.Ordinal);
        Assert.DoesNotContain("director.cs", collapsedText, StringComparison.Ordinal);
        Assert.DoesNotContain("EvalCertificate", collapsedText, StringComparison.Ordinal);

        // Expanded Developer Details & Source: shows EvalCertificate, scripts, features, and standing rules.
        var expandedRendered = MarketplaceViewRenderer.Render(SampleState() with
        {
            SelectedKind = "skill",
            SelectedId = bundle.Manifest.SkillId,
            SelectedSkill = bundle,
            BoundEntities = ["ai.llm", "conversation"],
            MissingEntities = [],
            ShowVerificationDrawer = true,
        });

        var allText = string.Join('\n', AllNodes(expandedRendered).Select(static n => n.ToString() ?? string.Empty));
        Assert.Contains("Creative Studio", allText, StringComparison.Ordinal);
        Assert.Contains("EvalCertificate", allText, StringComparison.Ordinal);
        Assert.Contains("Standing Rules", allText, StringComparison.Ordinal);
        Assert.Contains("director.cs", allText, StringComparison.Ordinal);
        Assert.Contains("creative-studio.feature", allText, StringComparison.Ordinal);
    }

    private static string[] RowKeys(Node root)
        => [.. AllNodes(root)
            .OfType<NavItemNode>()
            .Select(r => r.Key)
            .Concat(AllNodes(root).OfType<SettingRowNode>().Select(r => r.Key))
            .Where(static k => !string.IsNullOrEmpty(k))];

    private static IEnumerable<Node> AllNodes(object? value) => value switch
    {
        null or string => [],
        Node node => [node, .. node.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => AllNodes(p.GetValue(node)))],
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(AllNodes),
        _ => [],
    };
}
