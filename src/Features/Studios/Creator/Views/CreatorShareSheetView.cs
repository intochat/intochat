using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

internal static class CreatorShareSheetView
{
    public static Node Render(CreatorWorkspaceState state, CreatorView.Children? controls = null)
    {
        var sheet = state.ShareSheet;
        var behaviors = state.Behaviors.Length > 0 ? state.Behaviors : CreatorBehaviorCatalog.BuiltInBehaviors();
        var included = new HashSet<string>(sheet.IncludedScriptIds, StringComparer.Ordinal);
        var selected = behaviors.Where(b => included.Contains(b.ScriptId)).ToArray();
        var (publisher, experienceId, version) = ResolveIdentity(sheet);
        var previewBundle = selected.Length > 0
            ? CreatorBehaviorCatalog.BuildSkillBundle(publisher, experienceId, version, sheet.Title, sheet.Description, selected, sheet.RequiredRights, DateTimeOffset.UnixEpoch)
            : null;

        var pageSections = new List<Node> { BuildWizardHeader(sheet, selected, previewBundle, version, controls) };
        if (!string.IsNullOrWhiteSpace(sheet.Error)) { pageSections.Add(ErrorBoundaryCard("Publish error", sheet.Error, automationName: "Publish error")); }
        if (!string.IsNullOrWhiteSpace(sheet.PublishedPostId))
        {
            pageSections.Add(Banner("Skill Published to Marketplace",
                $"Published '{sheet.FullHandle}' (Post: {sheet.PublishedPostId}, SHA: {CreatorWorkbenchView.ShortSha(sheet.PublishedDigest, 12)}).", tone: "done"));
        }
        pageSections.Add(BuildIdentitySection(sheet));
        if (selected.FirstOrDefault() is { FeatureText.Length: > 0 } previewEntry)
        {
            pageSections.Add(CodeFeatureBlock(previewEntry.FeatureFileName, previewEntry.FeatureText, "gherkin", true, true, 220, previewEntry.FeatureFileName));
        }
        pageSections.Add(BuildPublishFooterSection(sheet, behaviors, included, selected, previewBundle?.Sha256 ?? string.Empty));
        return SettingsPage("creator-publish-page", "Publish Skill to Marketplace", pageSections, $"{sheet.FullHandle} · v{version}",
            backLabel: "Back to Skills", back: Sends(new CreatorShareSheetStep(Action: "close")));
    }

    private static (string Publisher, string ExperienceId, string Version) ResolveIdentity(CreatorShareSheetState sheet)
    {
        var rawSlug = string.IsNullOrWhiteSpace(sheet.ExperienceId) ? "draft" : sheet.ExperienceId.Trim().Trim('/');
        var slash = rawSlug.IndexOf('/', StringComparison.Ordinal);
        var publisher = slash > 0 ? rawSlug[..slash] : (string.IsNullOrWhiteSpace(sheet.PublisherHandle) ? "local" : sheet.PublisherHandle.Trim().Trim('/'));
        var expId = slash > 0 && slash + 1 < rawSlug.Length ? rawSlug[(slash + 1)..] : rawSlug;
        return (publisher, expId, string.IsNullOrWhiteSpace(sheet.Version) ? "1.0.0" : sheet.Version.Trim());
    }

    private static Node BuildWizardHeader(
        CreatorShareSheetState sheet, CreatorBehaviorEntry[] selected, SkillBundle? previewBundle, string version, CreatorView.Children? controls)
    {
        var step = Math.Clamp(sheet.Step, 1, 3);
        StepperItem[] steps = [
            new("step-1", "1. ExpertiseGraph", step > 1 ? StepperStatus.Done : StepperStatus.Active, "Zettels & routing rules"),
            new("step-2", "2. C# ISkill", step > 2 ? StepperStatus.Done : step == 2 ? StepperStatus.Active : StepperStatus.Pending, "Sandboxed scripts & .feature"),
            new("step-3", "3. Ed25519 .intochatskill", step == 3 ? StepperStatus.Active : StepperStatus.Pending, "Signed bundle export"),
        ];
        var stepperNode = controls?.Stepper is { } stepperFn
            ? stepperFn(CreatorView.ExportWizardStepperKey, new StepperProps(steps, ActiveStepId: $"step-{step}", AutomationName: "Export .intochatskill wizard"))
            : OverflowSafeActionRow([.. steps.Select((st, idx) => (st.Status == StepperStatus.Active ? PrimaryButton(st.Label) : SoftButton(st.Label))
                .Key($"share-step:{idx + 1}").Small().Sends(new CreatorShareSheetStep(Action: $"step:{idx + 1}")).ToNode())], maxVisible: 3, automationName: "Export wizard steps");
        return Card("1-Click .intochatskill Export Wizard", "Verify your expertise graph, sandboxed C# ISkill scripts, and Ed25519 signature before exporting.")[
            VStack(Space.Sm)[
                HStack(Space.Sm)[
                    Lottie(MotionAssets.SkillMastery, width: 44, height: 44, loop: true, autoplay: true, fallbackIcon: Icons.Sparkles, automationName: "Export wizard mastery"),
                    MasteryBadge(previewBundle is not null ? "Ready to sign" : "Select skills", passRate: previewBundle?.EvalCertificate.HeldOutPassAt1 ?? 0d,
                        ece: previewBundle?.EvalCertificate.ExpectedCalibrationError ?? 0d, state: previewBundle is not null ? "mastered" : "pending",
                        bddPassed: previewBundle?.EvalCertificate.BddPassedCount ?? 0, bddTotal: previewBundle?.EvalCertificate.BddTotalCount ?? 0, automationName: "Export bundle mastery"),
                    FlexSpacer(),
                    PrimaryButton("Export .intochatskill", "package").Key("share-wizard-pack").Small().Disabled(selected.Length == 0)
                        .Sends(new CreatorPackSkill(sheet.FullHandle, version, PublishToMarketplace: true)).ToNode()
                ],
                stepperNode
            ]
        ];
    }

    private static Node BuildIdentitySection(CreatorShareSheetState sheet)
        => SettingsSection("share-identity", "Package Identity",
        [
            SettingRow("share-row-publisher", "Publisher Handle", "Owner namespace under which this package is listed",
                below: TextField("Publisher", "local").Key("share-field-publisher").NoLabel().Value(sheet.PublisherHandle).SendsOnChange(new CreatorEditShareField("publisher")), icon: "user"),
            SettingRow("share-row-package-id", "Skill Package ID", "Slug identifier combined with your publisher handle",
                below: TextField("Skill Package ID", "my-skill").Key("share-field-experience").NoLabel().Value(sheet.ExperienceId).SendsOnChange(new CreatorEditShareField("experience-id")), icon: "package"),
            SettingRow("share-row-version", "Version", "Immutable release version (e.g. 1.0.0)",
                below: TextField("Version", "1.0.0").Key("share-field-version").NoLabel().Value(sheet.Version).SendsOnChange(new CreatorEditShareField("version")), icon: "tag"),
            SettingRow("share-row-title", "Display Title", "Human-readable title shown in Marketplace",
                below: TextField("Title", "My Skill").Key("share-field-title").NoLabel().Value(sheet.Title).SendsOnChange(new CreatorEditShareField("title"))),
            SettingRow("share-row-description", "Summary", "Describe triggers, Twin capabilities, and expected outcomes",
                below: MultilineField("Summary", "What does this skill do?").Key("share-field-description").NoLabel().Value(sheet.Description).SendsOnChange(new CreatorEditShareField("description"))),
        ]);

    private static Node BuildPublishFooterSection(
        CreatorShareSheetState sheet, CreatorBehaviorEntry[] behaviors, HashSet<string> included, CreatorBehaviorEntry[] selected, string previewDigest)
    {
        var toggles = behaviors.Select(b => GhostButton(b.ScriptId, included.Contains(b.ScriptId) ? Icons.Check : Icons.Plus)
            .Key($"share-toggle:{b.ScriptId}").Small().Style(OsMixStyles.FilterPill(included.Contains(b.ScriptId)))
            .Sends(new CreatorShareSheetStep(Action: $"toggle:{b.ScriptId}")).ToNode()).ToArray();
        var digestLine = string.IsNullOrWhiteSpace(previewDigest) ? "Select at least one skill before publishing." : $"Bundle SHA-256: {CreatorWorkbenchView.ShortSha(previewDigest, 16)}";
        return SettingsSection("share-publish-footer", "Included Skills & Publish",
        [
            SettingRow("share-row-scripts", "Bundled Skills", "Toggle which C# skills and paired .feature specs belong in this package",
                control: StatusWord(selected.Length > 0 ? StatusKind.Done : StatusKind.NeedsYou, string.Create(CultureInfo.InvariantCulture, $"{selected.Length} selected")),
                below: OverflowSafeActionRow(toggles, maxVisible: 4, automationName: "Bundled skill toggles")),
            SettingRow("share-row-digest", "Canonical SHA-256 Digest", digestLine, icon: "shield-check",
                control: OverflowSafeActionRow([
                    GhostButton("Close", "x").Key("share-close").Small().Sends(new CreatorShareSheetStep(Action: "close")).ToNode(),
                    PrimaryButton("Publish to Marketplace", "package").Key("share-publish").Small().Disabled(selected.Length == 0)
                        .Sends(new CreatorPublishExperienceBundle(sheet.FullHandle, sheet.Title, sheet.Description, sheet.Version, [.. selected.Select(static e => e.ScriptId)])).ToNode(),
                ], maxVisible: 2, automationName: "Publish actions")),
        ]);
    }
}
