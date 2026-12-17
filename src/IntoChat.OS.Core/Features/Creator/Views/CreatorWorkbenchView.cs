using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Clean, single-purpose C# Skills Studio workbench (backed by <c>ISkill</c> + <c>IBehaviorHost</c>)
/// and structured <see cref="SettingsPage"/> Marketplace Publish sheet.
/// </summary>
public static class CreatorWorkbenchView
{
    public static Node RenderWorkbench(CreatorWorkspaceState state, CreatorView.Children? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.ShareSheet.IsOpen)
        {
            return RenderShareSheet(state, controls);
        }

        var behavior = state.ActiveBehavior ?? CreatorBehaviorCatalog.BuiltInBehaviors()[0];
        var scenarioCount = CreatorBehaviorVerifier.CountScenarios(behavior.FeatureText);
        var matchingReport = state.LastScenarioRun is { } r
            && string.Equals(r.ScriptId, behavior.ScriptId, StringComparison.Ordinal)
            ? r
            : null;

        var triggersText = behavior.SubscribedSignals.Length > 0
            ? CreatorView.HumanizeSignalSubtitle(behavior.SubscribedSignals[0])
            : "Manual trigger";
        var contractsText = behavior.ScopedContracts.Length > 0
            ? $"Capabilities: {string.Join(", ", behavior.ScopedContracts)}"
            : "Local workspace scope";
        var subtitle = $"{triggersText} · {contractsText}";

        var trailing = new List<Node>();
        if (matchingReport is not null)
        {
            trailing.Add(StatusWord(
                matchingReport.Passed ? StatusKind.Done : StatusKind.Error,
                string.Create(CultureInfo.InvariantCulture, $"{matchingReport.PassedCount}/{matchingReport.TotalCount} passed ({matchingReport.ElapsedMs:0.0} ms)")));
        }
        else
        {
            trailing.Add(StatusWord(
                behavior.IsValid ? StatusKind.Done : StatusKind.Error,
                behavior.IsValid
                    ? "Verified"
                    : string.Create(CultureInfo.InvariantCulture, $"{behavior.ValidationErrors.Length} Error(s)")));
        }

        if (behavior.IsMounted)
        {
            trailing.Add(GhostButton("Unmount", "power-off")
                .Key($"behavior-unmount:{behavior.ScriptId}")
                .Small()
                .Sends(new CreatorUnmountBehavior(behavior.ScriptId))
                .ToNode());
        }

        var banners = new List<Node>();
        if (behavior.PendingRevision is { } pending)
        {
            banners.Add(RenderPendingSkillApprovalGate(behavior, pending));
        }

        if (!behavior.IsValid && behavior.ValidationErrors.Length > 0)
        {
            banners.Add(Banner("Compilation Errors", string.Join("\n", behavior.ValidationErrors), tone: "error"));
        }

        if (!string.IsNullOrWhiteSpace(behavior.LastError))
        {
            banners.Add(Banner("Runtime Error", behavior.LastError, tone: "error"));
        }

        var uiKitViolations = CreatorBehaviorVerifier.InspectUiKitConventions(behavior.CSharpSource);
        if (uiKitViolations.Length > 0)
        {
            banners.Add(Banner("UI Kit Guardrail", string.Join("\n", uiKitViolations), tone: "warn"));
        }

        var toolbarRow = HStack(Space.Sm)[
            RenderSkillTabBar(state, behavior, scenarioCount, controls),
            FlexSpacer(),
            state.SkillTab is "code" or "split"
                ? GhostButton(
                        state.ShowScriptEditor ? "Syntax View" : "Edit Code",
                        state.ShowScriptEditor ? "eye" : "pencil")
                    .Key("behavior-toggle-editor")
                    .Small()
                    .Sends(new CreatorToggleScriptEditor(!state.ShowScriptEditor))
                    .ToNode()
                : null
        ];

        var stage = state.SkillTab switch
        {
            "spec" => RenderFeatureSpecPane(behavior, matchingReport),
            "split" => ResponsiveSplit(
                RenderBehaviorScriptPane(state, behavior),
                RenderFeatureSpecPane(behavior, matchingReport),
                leadingExtent: 460,
                gap: Space.Lg),
            _ => RenderBehaviorScriptPane(state, behavior),
        };

        Node? bannerNode = banners.Count switch
        {
            0 => null,
            1 => banners[0],
            _ => VStack(Space.Sm, [.. banners]),
        };

        return WorkbenchPage(
            key: "creator-skills-workbench",
            title: behavior.DisplayName,
            subtitle: subtitle,
            headerActions: HStack(Space.Sm, [.. trailing]),
            toolbar: toolbarRow,
            banner: bannerNode,
            stage: stage);
    }

    private static Node RenderPendingSkillApprovalGate(CreatorBehaviorEntry behavior, PendingSkillRevision pending)
    {
        var currentVer = string.Create(CultureInfo.InvariantCulture, $"v{Math.Max(1, behavior.Version)}");
        var nextVer = string.Create(CultureInfo.InvariantCulture, $"v{Math.Max(1, behavior.Version) + 1}");
        var requestedContracts = pending.UnconsentedContracts.Length > 0
            ? string.Join(", ", pending.UnconsentedContracts)
            : (pending.ScopedContracts.Length > 0 ? string.Join(", ", pending.ScopedContracts) : "Local workspace only");
        var previousContracts = behavior.ConsentedContracts is { Length: > 0 } prev
            ? string.Join(", ", prev)
            : (behavior.ScopedContracts.Length > 0 ? string.Join(", ", behavior.ScopedContracts) : "None");
        var verificationText = pending.Verification is { } v
            ? (v.Passed
                ? string.Create(CultureInfo.InvariantCulture, $"{v.PassedScenarios}/{v.TotalScenarios} passed ({v.ElapsedMs:0.0} ms)")
                : string.Create(CultureInfo.InvariantCulture, $"{v.FailedScenarios} failed · {v.Summary}"))
            : "Verified AST & compilation";

        var approvalRows = new List<ApprovalRowNode>
        {
            new("Version", currentVer, nextVer),
            new("SHA-256 Digest", ShortSha(behavior.MountedSha256 ?? behavior.Sha256, 12), ShortSha(pending.Sha256, 12)),
            new("Twin Contracts", previousContracts, requestedContracts, Warn: pending.UnconsentedContracts.Length > 0),
            new("Verification", "", verificationText, Warn: pending.Verification is { Passed: false }),
        };

        return VStack(Space.Xs)[
            ApprovalCard(
                key: $"pending-skill-gate:{behavior.ScriptId}",
                id: $"skill-rev:{behavior.ScriptId}:{ShortSha(pending.Sha256, 8)}",
                title: $"Pending Self-Programming Update · {behavior.DisplayName}",
                summary: "@ino staged a verified C# skill revision requesting owner capability consent before hot-mounting.",
                rows: approvalRows,
                valueLabel: "Proposed Revision",
                systemName: "Ino",
                status: "pending",
                icon: "shield-alert",
                capabilityLabel: "Skill Consent"),
            CodeFeatureBlock($"{behavior.FileName} (staged revision)", pending.CSharpSource, "csharp", maxHeight: 220)
        ];
    }

    private static Node RenderSkillTabBar(
        CreatorWorkspaceState state,
        CreatorBehaviorEntry behavior,
        int scenarioCount,
        CreatorView.Children? controls)
    {
        var specLabel = scenarioCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{behavior.FeatureFileName} ({scenarioCount})")
            : behavior.FeatureFileName;
        if (controls?.TabStrip(CreatorView.SkillTabsKey, new TabStripProps(
            [
                new("code", behavior.FileName, Icon: "code"),
                new("spec", behavior.FeatureFileName, Icon: "check-square", Badge: scenarioCount > 0 ? string.Create(CultureInfo.InvariantCulture, $"{scenarioCount}") : null),
                new("split", "Split", Icon: "columns-2"),
            ],
            AutomationName: "Skill files",
            SelectedId: state.SkillTab)) is { } tabStrip)
        {
            return tabStrip;
        }

        return HStack(Space.Xs)[
            SkillTabButton("code", behavior.FileName, state.SkillTab == "code"),
            SkillTabButton("spec", specLabel, state.SkillTab == "spec"),
            SkillTabButton("split", "Split", state.SkillTab == "split")
        ];
    }

    private static Node SkillTabButton(string tabId, string label, bool active)
        => GhostButton(label)
            .Key($"skill-tab:{tabId}")
            .Small()
            .Style(OsMixStyles.FilterPill(active))
            .Sends(new CreatorSelectSkillTab(tabId));

    private static Node RenderBehaviorScriptPane(CreatorWorkspaceState state, CreatorBehaviorEntry behavior)
        => state.ShowScriptEditor
            ? VStack(Space.Xs)[
                MutedText(CreatorBehaviorVerifier.UiKitAuthoringGuidance),
                MultilineField(behavior.FileName, "// await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct)) { ... }")
                    .Key("behavior-script-editor")
                    .NoLabel()
                    .Value(behavior.CSharpSource)
                    .SendsOnChange(new CreatorEditBehaviorScript(behavior.ScriptId))
            ]
            : CodeFeatureBlock(behavior.FileName, behavior.CSharpSource, "csharp", maxHeight: 560);

    private static Node RenderFeatureSpecPane(
        CreatorBehaviorEntry behavior,
        CreatorScenarioRunReport? lastRun)
    {
        var children = new List<Node>();

        if (lastRun is not null)
        {
            if (!lastRun.Passed)
            {
                var failures = lastRun.Scenarios
                    .Where(static s => !s.Passed)
                    .Select(static s => $"{s.ScenarioName}: {s.Steps.FirstOrDefault(static st => !st.Passed)?.FailureMessage ?? "Failed"}")
                    .ToArray();
                children.Add(Banner(
                    string.Create(CultureInfo.InvariantCulture, $"{lastRun.FailedCount} Scenario(s) Failed"),
                    string.Join("\n", failures),
                    tone: "error"));
            }
            else
            {
                children.Add(Banner(
                    "All Scenarios Passed",
                    string.Create(CultureInfo.InvariantCulture, $"{lastRun.PassedCount}/{lastRun.TotalCount} verified in {lastRun.ElapsedMs:0.0} ms on TestOS."),
                    tone: "done"));
            }
        }

        children.Add(
            MultilineField(behavior.FeatureFileName, "Feature: ...\n\n  Scenario: ...\n    Given ...\n    When ...\n    Then ...")
                .Key("behavior-feature-editor")
                .NoLabel()
                .Value(behavior.FeatureText)
                .SendsOnChange(new CreatorEditBehaviorFeature(behavior.ScriptId)));

        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderShareSheet(CreatorWorkspaceState state, CreatorView.Children? controls = null)
    {
        var sheet = state.ShareSheet;
        var behaviors = state.Behaviors.Length > 0 ? state.Behaviors : CreatorBehaviorCatalog.BuiltInBehaviors();
        var included = new HashSet<string>(sheet.IncludedScriptIds, StringComparer.Ordinal);
        var selectedEntries = behaviors.Where(b => included.Contains(b.ScriptId)).ToArray();

        var rawSlug = string.IsNullOrWhiteSpace(sheet.ExperienceId) ? "draft" : sheet.ExperienceId.Trim().Trim('/');
        var slash = rawSlug.IndexOf('/', StringComparison.Ordinal);
        var publisher = slash > 0
            ? rawSlug[..slash]
            : (string.IsNullOrWhiteSpace(sheet.PublisherHandle) ? "local" : sheet.PublisherHandle.Trim().Trim('/'));
        var experienceId = slash > 0 && slash + 1 < rawSlug.Length ? rawSlug[(slash + 1)..] : rawSlug;
        var version = string.IsNullOrWhiteSpace(sheet.Version) ? "1.0.0" : sheet.Version.Trim();
        var previewBundle = selectedEntries.Length > 0
            ? CreatorBehaviorCatalog.BuildSkillBundle(
                publisher,
                experienceId,
                version,
                sheet.Title,
                sheet.Description,
                selectedEntries,
                sheet.RequiredRights,
                DateTimeOffset.UnixEpoch)
            : null;
        var previewDigest = previewBundle?.Sha256 ?? string.Empty;

        var scriptToggles = behaviors.Select(b =>
        {
            var active = included.Contains(b.ScriptId);
            return GhostButton(active ? $"✓ {b.ScriptId}" : $"+ {b.ScriptId}", active ? Icons.Check : Icons.Plus)
                .Key($"share-toggle:{b.ScriptId}")
                .Small()
                .Style(OsMixStyles.FilterPill(active))
                .Sends(new CreatorShareSheetStep(Action: $"toggle:{b.ScriptId}"))
                .ToNode();
        }).ToArray();

        var currentStep = Math.Clamp(sheet.Step, 1, 3);
        StepperItem[] wizardSteps =
        [
            new("step-1", "1. ExpertiseGraph", currentStep > 1 ? StepperStatus.Done : StepperStatus.Active, "Zettels & routing rules"),
            new("step-2", "2. C# ISkill", currentStep > 2 ? StepperStatus.Done : currentStep == 2 ? StepperStatus.Active : StepperStatus.Pending, "Sandboxed scripts & .feature"),
            new("step-3", "3. Ed25519 .intochatskill", currentStep == 3 ? StepperStatus.Active : StepperStatus.Pending, "Signed bundle export"),
        ];
        Node wizardHeader = Card(
            "1-Click .intochatskill Export Wizard",
            "Verify your expertise graph, sandboxed C# ISkill scripts, and Ed25519 signature before exporting.")[
            VStack(Space.Sm)[
                HStack(Space.Sm)[
                    Lottie(
                        MotionAssets.SkillMastery,
                        width: 44,
                        height: 44,
                        loop: true,
                        autoplay: true,
                        fallbackIcon: Icons.Sparkles,
                        automationName: "Export wizard mastery"),
                    MasteryBadge(
                        previewBundle is not null ? "Ready to sign" : "Select skills",
                        passRate: previewBundle?.EvalCertificate.HeldOutPassAt1 ?? 0d,
                        ece: previewBundle?.EvalCertificate.ExpectedCalibrationError ?? 0d,
                        state: previewBundle is not null ? "mastered" : "pending",
                        bddPassed: previewBundle?.EvalCertificate.BddPassedCount ?? 0,
                        bddTotal: previewBundle?.EvalCertificate.BddTotalCount ?? 0,
                        automationName: "Export bundle mastery"),
                    FlexSpacer(),
                    PrimaryButton("Export .intochatskill", "package")
                        .Key("share-wizard-pack")
                        .Small()
                        .Disabled(selectedEntries.Length == 0)
                        .Sends(new CreatorPackSkill(sheet.FullHandle, version, PublishToMarketplace: true))
                        .ToNode()
                ],
                controls?.Stepper is { } stepperFn
                    ? stepperFn(CreatorView.ExportWizardStepperKey, new StepperProps(wizardSteps, ActiveStepId: $"step-{currentStep}", AutomationName: "Export .intochatskill wizard"))
                    : OverflowSafeActionRow(
                        [
                            .. wizardSteps.Select((st, idx) => (st.Status == StepperStatus.Active ? PrimaryButton(st.Label) : SoftButton(st.Label))
                                .Key($"share-step:{idx + 1}")
                                .Small()
                                .Sends(new CreatorShareSheetStep(Action: $"step:{idx + 1}"))
                                .ToNode())
                        ],
                        maxVisible: 3,
                        automationName: "Export wizard steps")
            ]
        ];

        var pageSections = new List<Node>
        {
            wizardHeader,
        };

        if (!string.IsNullOrWhiteSpace(sheet.Error))
        {
            pageSections.Add(ErrorBoundaryCard("Publish error", sheet.Error, automationName: "Publish error"));
        }

        if (!string.IsNullOrWhiteSpace(sheet.PublishedPostId))
        {
            pageSections.Add(Banner(
                "Skill Published to Marketplace",
                $"Published '{sheet.FullHandle}' (Post: {sheet.PublishedPostId}, SHA: {ShortSha(sheet.PublishedDigest, 12)}).",
                tone: "done"));
        }

        pageSections.Add(SettingsSection(
            "share-identity",
            "Package Identity",
            [
                SettingRow(
                    "share-row-publisher",
                    "Publisher Handle",
                    "Owner namespace under which this package is listed",
                    below: TextField("Publisher", "local")
                        .Key("share-field-publisher")
                        .NoLabel()
                        .Value(sheet.PublisherHandle)
                        .SendsOnChange(new CreatorEditShareField("publisher")),
                    icon: "user"),
                SettingRow(
                    "share-row-package-id",
                    "Skill Package ID",
                    "Slug identifier combined with your publisher handle",
                    below: TextField("Skill Package ID", "my-skill")
                        .Key("share-field-experience")
                        .NoLabel()
                        .Value(sheet.ExperienceId)
                        .SendsOnChange(new CreatorEditShareField("experience-id")),
                    icon: "package"),
                SettingRow(
                    "share-row-version",
                    "Version",
                    "Immutable release version (e.g. 1.0.0)",
                    below: TextField("Version", "1.0.0")
                        .Key("share-field-version")
                        .NoLabel()
                        .Value(sheet.Version)
                        .SendsOnChange(new CreatorEditShareField("version")),
                    icon: "tag"),
                SettingRow(
                    "share-row-title",
                    "Display Title",
                    "Human-readable title shown in Marketplace",
                    below: TextField("Title", "My Skill")
                        .Key("share-field-title")
                        .NoLabel()
                        .Value(sheet.Title)
                        .SendsOnChange(new CreatorEditShareField("title"))),
                SettingRow(
                    "share-row-description",
                    "Summary",
                    "Describe triggers, Twin capabilities, and expected outcomes",
                    below: MultilineField("Summary", "What does this skill do?")
                        .Key("share-field-description")
                        .NoLabel()
                        .Value(sheet.Description)
                        .SendsOnChange(new CreatorEditShareField("description"))),
            ]));

        var digestLine = string.IsNullOrWhiteSpace(previewDigest)
            ? "Select at least one skill before publishing."
            : $"Bundle SHA-256: {ShortSha(previewDigest, 16)}";

        var previewEntry = selectedEntries.FirstOrDefault();
        if (previewEntry is not null && !string.IsNullOrWhiteSpace(previewEntry.FeatureText))
        {
            pageSections.Add(CodeFeatureBlock(
                previewEntry.FeatureFileName,
                previewEntry.FeatureText,
                language: "gherkin",
                showLineNumbers: true,
                allowCopy: true,
                maxHeight: 220,
                automationName: previewEntry.FeatureFileName));
        }

        pageSections.Add(SettingsSection(
            "share-publish-footer",
            "Included Skills & Publish",
            [
                SettingRow(
                    "share-row-scripts",
                    "Bundled Skills",
                    "Toggle which C# skills and paired .feature specs belong in this package",
                    control: StatusWord(
                        selectedEntries.Length > 0 ? StatusKind.Done : StatusKind.NeedsYou,
                        string.Create(CultureInfo.InvariantCulture, $"{selectedEntries.Length} selected")),
                    below: OverflowSafeActionRow(scriptToggles, maxVisible: 4, automationName: "Bundled skill toggles")),
                SettingRow(
                    "share-row-digest",
                    "Canonical SHA-256 Digest",
                    digestLine,
                    icon: "shield-check",
                    control: OverflowSafeActionRow(
                    [
                        GhostButton("Close", "x")
                            .Key("share-close")
                            .Small()
                            .Sends(new CreatorShareSheetStep(Action: "close"))
                            .ToNode(),
                        PrimaryButton("Publish to Marketplace", "package")
                            .Key("share-publish")
                            .Small()
                            .Disabled(selectedEntries.Length == 0)
                            .Sends(new CreatorPublishExperienceBundle(
                                Handle: sheet.FullHandle,
                                Title: sheet.Title,
                                Description: sheet.Description,
                                Version: sheet.Version,
                                ScriptIds: [.. selectedEntries.Select(static e => e.ScriptId)]))
                            .ToNode(),
                    ], maxVisible: 2, automationName: "Publish actions")),
            ]));

        return SettingsPage(
            key: "creator-publish-page",
            title: "Publish Skill to Marketplace",
            sections: pageSections,
            line: $"{sheet.FullHandle} · v{version}",
            backLabel: "Back to Skills",
            back: Sends(new CreatorShareSheetStep(Action: "close")));
    }

    private static string ShortSha(string? sha, int length = 8)
    {
        if (string.IsNullOrWhiteSpace(sha))
        {
            return "none";
        }

        return sha.Length <= length ? sha : sha[..length];
    }
}
