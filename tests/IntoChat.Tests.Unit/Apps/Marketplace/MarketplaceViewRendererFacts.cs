using IntoChat.Capabilities.Mesh;
using IntoChat.Graph;
using IntoChat.UI;
using IntoChat.Apps.Marketplace;
using IntoChat.Apps.Skills;
using IntoChat.Modules.Apps;

namespace IntoChat.Apps.Tests.Unit.Marketplace;

public sealed class MarketplaceViewRendererFacts
{
    private static MarketplaceAppState SampleState(string tab = "apps", string category = "all", string search = "", string skillFilter = "all") =>
        new(
            Tab: tab,
            Category: category,
            SearchQuery: search,
            SkillFilter: skillFilter,
            Skills:
            [
                new SoftwareSkillManifest("alice/standup-digest", "alice", "1.0.0", "Standup Digest", "Daily standup summaries", "sparkles", "Productivity", [], 0, 0, 0, 1, 1, 1024L, "abc123", DateTimeOffset.UtcNow),
                new SoftwareSkillManifest("bob/issue-triager", "bob", "1.0.0", "Issue Triager", "Triages GitHub issues", "git-branch", "Developer", [], 0, 1, 0, 0, 1, 1024L, "def456", DateTimeOffset.UtcNow),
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

        Assert.Equal(["marketplace:skill:alice/standup-digest"], RowKeys(MarketplaceViewRenderer.Render(SampleState(tab: "skills", skillFilter: "reactive"))));
        Assert.Equal(["marketplace:skill:bob/issue-triager"], RowKeys(MarketplaceViewRenderer.Render(SampleState(tab: "skills", skillFilter: "playbook"))));
    }

    [Fact]
    public void Render_SkillSourceDrawer_ShowsSingleSelectedFileInsteadOfStackedCodeWall()
    {
        var manifest = new SoftwareSkillManifest("intochat/software-engineering", "intochat", "1.0.0", "Software Engineering", "Autonomous SWE skills", "code-2", "Skill", ["IOrchestrator"], 0, 0, 0, 2, 2, 2048L, "abcdef0123456789", DateTimeOffset.UtcNow, ["engineer"]);
        var bundle = new SoftwareSkillPackage(
            manifest,
            [],
            [],
            null,
            [new SoftwareBehaviorScript("swe/intake", "// intake script", "111"), new SoftwareBehaviorScript("swe/architect", "// architect script", "222")],
            [new SoftwareFeatureFile("swe-intake.feature", "Feature: Intake"), new SoftwareFeatureFile("swe-delivery.feature", "Feature: Delivery")],
            new EvalCertificate("abcdef0123456789", 1, 0.95, 0.60, 0.70, 0.01, 0, 2, 2, DateTimeOffset.UtcNow, string.Empty, string.Empty),
            string.Empty,
            "abcdef0123456789");

        var collapsedRender = MarketplaceViewRenderer.Render(SampleState(tab: "skills") with { SelectedKind = "skill", SelectedId = bundle.Manifest.SkillId, SelectedSkill = bundle, ShowVerificationDrawer = false });
        Assert.DoesNotContain(AllNodes(collapsedRender).OfType<CodeBlockNode>(), static _ => true);

        var defaultRender = MarketplaceViewRenderer.Render(SampleState(tab: "skills") with { SelectedKind = "skill", SelectedId = bundle.Manifest.SkillId, SelectedSkill = bundle, ShowVerificationDrawer = true });
        var singleDefault = Assert.Single(AllNodes(defaultRender).OfType<CodeBlockNode>());
        Assert.Equal("intake.cs", singleDefault.AutomationName);

        var featureRender = MarketplaceViewRenderer.Render(SampleState(tab: "skills") with { SelectedKind = "skill", SelectedId = bundle.Manifest.SkillId, SelectedSkill = bundle, SelectedFile = "feature:swe-delivery.feature", ShowVerificationDrawer = true });
        var singleFeature = Assert.Single(AllNodes(featureRender).OfType<CodeBlockNode>());
        Assert.Equal("swe-delivery.feature", singleFeature.AutomationName);
    }

    [Fact]
    public void Render_DeduplicatesSkillsAndApps_AndReportsExactUnifiedTabCounts()
    {
        var state = CreateDuplicateCatalogState();
        var rendered = MarketplaceViewRenderer.Render(state);
        var rows = RowKeys(rendered);
        Assert.Equal(rows.Length, rows.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(9, rows.Count(static k => k.StartsWith("marketplace:skill:", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("Apps (2)", AllNodes(rendered).OfType<Button>().Single(static b => b.Key == "marketplace:tab:apps").Label);
        Assert.Equal("Knowledge Packs (1)", AllNodes(rendered).OfType<Button>().Single(static b => b.Key == "marketplace:tab:knowledge packs").Label);
        Assert.Equal("Skills (9)", AllNodes(rendered).OfType<Button>().Single(static b => b.Key == "marketplace:tab:skills").Label);
    }

    private static MarketplaceAppState CreateDuplicateCatalogState()
    {
        var guardian = CodebaseGuardianSkill.Bundle.Manifest;
        var removeBg = ShippedSkillCatalog.FindById("intochat/remove-background")!.Manifest;
        var creativeStudio = LottieCreatorSkill.Bundle.Manifest;
        var swePack = CodebaseGuardianSkill.Bundle.Manifest with { SkillId = "intochat/software-engineering", Title = "Software Engineering" };
        var baseSample = SampleState(tab: "skills");
        return baseSample with
        {
            Skills =
            [
                guardian, guardian with { SkillId = "IntoChat/Codebase-Guardian" }, SeniorCSharpDddArchitectSkill.Bundle.Manifest,
                removeBg, removeBg with { SkillId = "intochat/smart-remove-background" },
                MeetingZettelkastenSkill.Bundle.Manifest, SalesIcpQualifierSkill.Bundle.Manifest,
                creativeStudio, creativeStudio with { SkillId = "IntoChat/Lottie-Creator" },
                swePack, swePack with { SkillId = "SoftwareEngineering" },
                baseSample.Skills![0], baseSample.Skills[0] with { SkillId = "Alice/Standup-Digest" }, baseSample.Skills[1],
            ],
            Apps = [baseSample.Apps![0], baseSample.Apps[0] with { Publisher = "ALICE", Name = "Tasks" }, baseSample.Apps[1]],
        };
    }

    [Fact]
    public void Render_SkillDetail_RendersUnifiedCapabilityPackWithEvalCertificateScriptsFeaturesAndOwnerRules()
    {
        var detailBase = CreateSkillDetailBaseState();
        var collapsedText = string.Join('\n', AllNodes(MarketplaceViewRenderer.Render(detailBase)).Select(static n => n.ToString() ?? string.Empty));
        Assert.Contains("Lottie Creator", collapsedText, StringComparison.Ordinal);
        Assert.Contains("Developer Details & Source", collapsedText, StringComparison.Ordinal);
        Assert.DoesNotContain("EvalCertificate", collapsedText, StringComparison.Ordinal);

        var allText = string.Join('\n', AllNodes(MarketplaceViewRenderer.Render(detailBase with { ShowVerificationDrawer = true })).Select(static n => n.ToString() ?? string.Empty));
        Assert.Contains("EvalCertificate", allText, StringComparison.Ordinal);
    }

    private static MarketplaceAppState CreateSkillDetailBaseState()
    {
        var bundle = LottieCreatorSkill.Bundle;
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
