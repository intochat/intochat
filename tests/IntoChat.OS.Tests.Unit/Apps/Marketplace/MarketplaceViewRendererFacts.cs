using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Graph;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Tests.Unit.Marketplace;

public sealed class MarketplaceViewRendererFacts
{
    private static MarketplaceAppState SampleState(string tab = "apps", string category = "all", string search = "", string skillFilter = "all") =>
        new(
            Tab: tab,
            Category: category,
            SearchQuery: search,
            SkillFilter: skillFilter,
            Experiences:
            [
                new ExperienceManifest("alice/standup-digest", "alice", "1.0.0", "Standup Digest", "Daily standup summaries", "sparkles", "Productivity", [], [], "abc123", 1, 1, 0),
                new ExperienceManifest("bob/issue-triager", "bob", "1.0.0", "Issue Triager", "Triages GitHub issues", "git-branch", "Developer", [], [], "def456", 0, 1, 0),
            ],
            Apps:
            [
                new GalleryEntry("others", "alice", "tasks", "Tasks App", "Track tasks", "check", false, false, null, "app"),
                new GalleryEntry("others", "bob", "sprint-planner", "Sprint Planner", "Plan sprints", "calendar", false, false, null, "Productivity"),
                new GalleryEntry("others", "", "gmail", "Gmail", "Email connector", "mail", false, false, null, "connection", "gmail"),
            ],
            KnowledgePacks:
            [
                new KnowledgePackManifest(new ShardCid(new string('a', 64)), new BrainId("owner"), "Orleans Patterns", "1.0.0", new ShardCid(new string('1', 64)), 120, 340, DateTimeOffset.UtcNow, [1, 2, 3]),
            ]);

    [Fact]
    public void Render_ExposesExactThreeTabs_AppsKnowledgePacksAndSkillsWithFilterChips()
    {
        var appsNode = MarketplaceViewRenderer.Render(SampleState(tab: "apps"));
        var buttonKeys = AllNodes(appsNode).OfType<Button>().Select(static b => b.Key).Where(static k => !string.IsNullOrEmpty(k)).ToArray();

        Assert.Contains("marketplace:tab:apps", buttonKeys);
        Assert.Contains("marketplace:tab:knowledge packs", buttonKeys);
        Assert.Contains("marketplace:tab:skills", buttonKeys);
        Assert.DoesNotContain("marketplace:tab:all", buttonKeys);
        Assert.DoesNotContain("marketplace:tab:experiences", buttonKeys);

        var appRows = RowKeys(appsNode);
        Assert.Contains("marketplace:app:alice/tasks", appRows);
        Assert.Contains("marketplace:app:bob/sprint-planner", appRows);
        Assert.DoesNotContain("marketplace:app:/gmail", appRows);

        var packRows = RowKeys(MarketplaceViewRenderer.Render(SampleState(tab: "knowledge packs")));
        Assert.Equal([$"marketplace:pack:{new string('a', 64)}"], packRows);

        var skillsNode = MarketplaceViewRenderer.Render(SampleState(tab: "skills"));
        var skillButtons = AllNodes(skillsNode).OfType<Button>().Select(static b => b.Key).Where(static k => !string.IsNullOrEmpty(k)).ToArray();
        Assert.Contains("marketplace:skill-filter:all", skillButtons);
        Assert.Contains("marketplace:skill-filter:reactive", skillButtons);
        Assert.Contains("marketplace:skill-filter:micro-model", skillButtons);
        Assert.Contains("marketplace:skill-filter:playbook", skillButtons);

        Assert.Equal(["marketplace:exp:alice/standup-digest"], RowKeys(MarketplaceViewRenderer.Render(SampleState(tab: "skills", skillFilter: "reactive"))));
        Assert.Equal(["marketplace:exp:bob/issue-triager"], RowKeys(MarketplaceViewRenderer.Render(SampleState(tab: "skills", skillFilter: "playbook"))));
    }

    [Fact]
    public void Render_ExperienceDetail_ShowsSingleSelectedFileInsteadOfStackedCodeWall()
    {
        var bundle = new ExperienceBundle(
            new ExperienceManifest("into-chat/software-engineering", "into-chat", "1.0.0", "Software Engineering", "Autonomous SWE skills", "code-2", "Experience", ["engineer"], ["IWork"], "abcdef0123456789", 2, 2, 0),
            [new ExperienceBehaviorScript("swe/intake", "// intake script", "111"), new ExperienceBehaviorScript("swe/architect", "// architect script", "222")],
            [new ExperienceFeatureFile("swe-intake.feature", "Feature: Intake"), new ExperienceFeatureFile("swe-delivery.feature", "Feature: Delivery")],
            []);

        var collapsedRender = MarketplaceViewRenderer.Render(SampleState(tab: "skills") with { SelectedKind = "experience", SelectedId = bundle.Manifest.ExperienceId, SelectedExperience = bundle, ShowVerificationDrawer = false });
        Assert.DoesNotContain(AllNodes(collapsedRender).OfType<Surface>(), static s => s.Kind.StartsWith("code:", StringComparison.Ordinal));

        var defaultRender = MarketplaceViewRenderer.Render(SampleState(tab: "skills") with { SelectedKind = "experience", SelectedId = bundle.Manifest.ExperienceId, SelectedExperience = bundle, ShowVerificationDrawer = true });
        var singleDefault = Assert.Single(AllNodes(defaultRender).OfType<Surface>(), static s => s.Kind.StartsWith("code:", StringComparison.Ordinal));
        Assert.Equal("intake.cs", singleDefault.Title);

        var featureRender = MarketplaceViewRenderer.Render(SampleState(tab: "skills") with { SelectedKind = "experience", SelectedId = bundle.Manifest.ExperienceId, SelectedExperience = bundle, SelectedFile = "feature:swe-delivery.feature", ShowVerificationDrawer = true });
        var singleFeature = Assert.Single(AllNodes(featureRender).OfType<Surface>(), static s => s.Kind.StartsWith("code:", StringComparison.Ordinal));
        Assert.Equal("swe-delivery.feature", singleFeature.Title);
    }

    [Fact]
    public void Render_DeduplicatesSkillsExperiencesAndApps_AndReportsExactUnifiedTabCounts()
    {
        var state = CreateDuplicateCatalogState();
        var rendered = MarketplaceViewRenderer.Render(state);
        var rows = RowKeys(rendered);
        Assert.Equal(rows.Length, rows.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(7, rows.Count(static k => k.StartsWith("marketplace:skill:", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(2, rows.Count(static k => k.StartsWith("marketplace:exp:", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("Skills (9)", AllNodes(rendered).OfType<Button>().Single(static b => b.Key == "marketplace:tab:skills").Label);

        var capturedTabs = CaptureRenderedTabs(state);
        Assert.NotNull(capturedTabs);
        Assert.Equal(["apps", "knowledge packs", "skills"], capturedTabs!.Items.Select(static t => t.Id).ToArray());
        Assert.Equal("9", capturedTabs.Items.Single(static t => t.Id == "skills").Badge);
    }

    private static MarketplaceAppState CreateDuplicateCatalogState()
    {
        var guardian = CodebaseGuardianSkill.Bundle.Manifest;
        var removeBg = ShippedSkillCatalog.FindById("intochat/remove-background")!.Manifest;
        var creativeStudio = IntoChat.CreativeStudio.CreativeStudioSkill.Bundle.Manifest;
        var swePack = IntoChat.SoftwareEngineering.SoftwareEngineeringSkill.Bundle.Manifest;
        var baseSample = SampleState(tab: "skills");
        return baseSample with
        {
            Skills =
            [
                guardian, guardian with { SkillId = "IntoChat/Codebase-Guardian" }, SeniorCSharpDddArchitectSkill.Bundle.Manifest,
                removeBg, removeBg with { SkillId = "intochat/smart-remove-background" },
                MeetingZettelkastenSkill.Bundle.Manifest, SalesIcpQualifierSkill.Bundle.Manifest,
                creativeStudio, creativeStudio with { SkillId = "into-chat/creative-studio" },
                swePack, swePack with { SkillId = "SoftwareEngineering" },
            ],
            Experiences = [baseSample.Experiences![0], baseSample.Experiences[0] with { ExperienceId = "Alice/Standup-Digest" }, baseSample.Experiences[1]],
            Apps = [baseSample.Apps![0], baseSample.Apps[0] with { Publisher = "ALICE", Name = "Tasks" }, baseSample.Apps[1]],
        };
    }

    private static TabStripProps? CaptureRenderedTabs(MarketplaceAppState state)
    {
        TabStripProps? capturedTabs = null;
        var kit = new ScreenControlKit((_, key, props) =>
        {
            if (key == "marketplace:tabs" && props is TabStripProps ts) { capturedTabs = ts; }
            return new NeuronRef("control.mock", key);
        });
        _ = MarketplaceViewRenderer.Render(state, kit);
        return capturedTabs;
    }

    [Fact]
    public void Render_SkillDetail_RendersUnifiedCapabilityPackWithEvalCertificateScriptsFeaturesAndOwnerRules()
    {
        var detailBase = CreateSkillDetailBaseState();
        var collapsedText = string.Join('\n', AllNodes(MarketplaceViewRenderer.Render(detailBase)).Select(static n => n.ToString() ?? string.Empty));
        Assert.Contains("Creative Studio", collapsedText, StringComparison.Ordinal);
        Assert.Contains("Developer Details & Source", collapsedText, StringComparison.Ordinal);
        Assert.DoesNotContain("EvalCertificate", collapsedText, StringComparison.Ordinal);

        var allText = string.Join('\n', AllNodes(MarketplaceViewRenderer.Render(detailBase with { ShowVerificationDrawer = true })).Select(static n => n.ToString() ?? string.Empty));
        Assert.Contains("EvalCertificate", allText, StringComparison.Ordinal);
        Assert.Contains("Standing Rules", allText, StringComparison.Ordinal);
        Assert.Contains("director.cs", allText, StringComparison.Ordinal);
    }

    private static MarketplaceAppState CreateSkillDetailBaseState()
    {
        var bundle = IntoChat.CreativeStudio.CreativeStudioSkill.Bundle;
        return SampleState(tab: "skills") with
        {
            SelectedKind = "skill",
            SelectedId = bundle.Manifest.SkillId,
            SelectedSkill = bundle,
            BoundEntities = ["ai.llm", "conversation"],
            MissingEntities = [],
            ShowVerificationDrawer = false,
        };
    }

    private static string[] RowKeys(Node root)
        => [.. AllNodes(root).OfType<NavItemNode>().Select(r => r.Key).Concat(AllNodes(root).OfType<SettingRowNode>().Select(r => r.Key)).Where(static k => !string.IsNullOrEmpty(k))];

    private static IEnumerable<Node> AllNodes(object? value) => value switch
    {
        null or string => [],
        Node node => [node, .. node.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => AllNodes(p.GetValue(node)))],
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(AllNodes),
        _ => [],
    };
}
