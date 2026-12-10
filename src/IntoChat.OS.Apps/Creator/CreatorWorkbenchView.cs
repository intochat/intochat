using System.Globalization;
using DigitalBrain.Testing.Bdd;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Clean 2-pane Creator Skills Studio Stage (backed by <c>ISkill</c> + <c>IBehaviorHost</c>),
/// embedded Marketplace Skill preview/installer, and 1-step Skill Publish card.
/// </summary>
public static class CreatorWorkbenchView
{
    public static Node RenderWorkbench(CreatorWorkspaceState state, CreatorView.Children? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.ShareSheet.IsOpen)
        {
            return RenderShareSheet(state);
        }

        if (string.Equals(state.SidebarTab, "marketplace", StringComparison.OrdinalIgnoreCase))
        {
            return RenderMarketplaceSkillStage(state);
        }

        var behavior = state.ActiveBehavior ?? CreatorBehaviorCatalog.BuiltInBehaviors()[0];
        var parsedFeature = CreatorBehaviorVerifier.ParseFeature(behavior.FeatureText);
        var hasPending = behavior.PendingRevision is not null
            || (!string.IsNullOrWhiteSpace(state.PendingMountConsentPlanId)
                && string.Equals(state.PendingMountConsentScriptId, behavior.ScriptId, StringComparison.Ordinal));

        var mountPill = hasPending
            ? StatusPill(StatusKind.NeedsYou, "Needs Approval")
            : behavior.IsMounted
                ? StatusPill(
                    behavior.MountStatus == BehaviorMountStatus.Faulted ? StatusKind.Error : StatusKind.Done,
                    $"v{Math.Max(1, behavior.Version)} · Active")
                : StatusPill(StatusKind.Idle, "Draft");

        var headerActions = new List<Node>
        {
            mountPill,
            StatusPill(
                behavior.IsValid ? StatusKind.Done : StatusKind.Error,
                behavior.IsValid ? "Valid" : $"{behavior.ValidationErrors.Length} Error(s)"),
        };

        if (behavior.IsMounted)
        {
            headerActions.Add(
                GhostButton("Unmount", "power-off")
                    .Key($"behavior-unmount:{behavior.ScriptId}")
                    .Small()
                    .Sends(new CreatorUnmountBehavior(behavior.ScriptId)));
        }

        var subtitle = behavior.IsMounted && behavior.ProcessedCount > 0
            ? $"{behavior.ScriptId} · {behavior.ProcessedCount} event(s) handled"
            : behavior.ScriptId;

        var header = HeaderBar(
            behavior.DisplayName,
            subtitle,
            [.. headerActions]);

        var wiringBar = RenderWiringStrip(behavior);
        var tabBar = RenderSkillTabBar(state, parsedFeature.Scenarios.Count, controls);
        var activeTabBody = state.SkillTab == "spec"
            ? RenderFeatureSpecPane(behavior, parsedFeature, state.LastScenarioRun)
            : RenderBehaviorScriptPane(state, behavior);

        var sections = new List<Node> { header, wiringBar };

        if (behavior.PendingRevision is { } pending)
        {
            var unconsented = pending.UnconsentedContracts.Length > 0
                ? string.Join(", ", pending.UnconsentedContracts)
                : string.Join(", ", pending.ScopedContracts);
            sections.Add(Card(
                "Pending Skill Update from @ino",
                $"Requires owner approval for contracts: {unconsented}")[
                HStack(Space.Xs)[
                    PrimaryButton("Approve & Mount", Icons.Check)
                        .Key("behavior-approve-pending-card")
                        .Small()
                        .Sends(new CreatorApproveSkill(behavior.ScriptId)),
                    StatusPill(StatusKind.Idle, $"SHA · {ShortSha(pending.Sha256, 12)}")
                ],
                CodeBlock(behavior.FileName, pending.CSharpSource, "csharp", maxHeight: 200)
            ]);
        }

        if (!behavior.IsValid && behavior.ValidationErrors.Length > 0)
        {
            sections.Add(Banner("Compilation Errors", string.Join("\n", behavior.ValidationErrors), tone: "error"));
        }

        if (!string.IsNullOrWhiteSpace(behavior.LastError))
        {
            sections.Add(Banner("Runtime Error", behavior.LastError, tone: "error"));
        }

        sections.Add(tabBar);
        sections.Add(activeTabBody);

        return VStack(Space.Md, [.. sections]);
    }

    private static Node RenderWiringStrip(CreatorBehaviorEntry behavior)
    {
        var consented = new HashSet<string>(behavior.ConsentedContracts ?? [], StringComparer.OrdinalIgnoreCase);
        var triggers = behavior.SubscribedSignals.Length > 0
            ? behavior.SubscribedSignals.Select(static s => (Node)StatusPill(StatusKind.Done, $"On: {s}")).ToArray()
            : [StatusPill(StatusKind.Idle, "No triggers")];

        var contracts = behavior.ScopedContracts.Length > 0
            ? behavior.ScopedContracts.Select(c =>
                (Node)StatusPill(
                    consented.Contains(c) || behavior.IsMounted ? StatusKind.Done : StatusKind.Working,
                    $"Uses: {c}")).ToArray()
            : [StatusPill(StatusKind.Idle, "No external twins")];

        return Toolbar([
            .. triggers,
            MutedText("→"),
            .. contracts,
        ]);
    }

    private static Node RenderSkillTabBar(CreatorWorkspaceState state, int scenarioCount, CreatorView.Children? controls)
    {
        var specLabel = scenarioCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Test (.feature · {scenarioCount})")
            : "Test (.feature)";
        if (controls?.TabStrip(CreatorView.SkillTabsKey, new TabStripProps(
            [
                new("code", "Code (C#)"),
                new("spec", specLabel),
            ],
            AutomationName: "Skill view",
            SelectedId: state.SkillTab)) is { } tabStrip)
        {
            return tabStrip;
        }

        return HStack(Space.Xs)[
            SkillTabButton("code", "Code (C#)", state.SkillTab != "spec"),
            SkillTabButton("spec", specLabel, state.SkillTab == "spec")
        ];
    }

    private static Node SkillTabButton(string tabId, string label, bool active)
        => (active ? PrimaryButton(label) : GhostButton(label))
            .Key($"skill-tab:{tabId}")
            .Small()
            .Style(OsMixStyles.FilterPill(active))
            .Sends(new CreatorSelectSkillTab(tabId));

    private static Node RenderFeatureSpecPane(
        CreatorBehaviorEntry behavior,
        GherkinFeature parsedFeature,
        CreatorScenarioRunReport? lastRun)
    {
        var children = new List<Node>();

        if (lastRun is not null && string.Equals(lastRun.ScriptId, behavior.ScriptId, StringComparison.Ordinal))
        {
            children.Add(RenderScenarioRunCard(lastRun));
        }
        else if (parsedFeature.Scenarios.Count > 0)
        {
            var previewRows = parsedFeature.Scenarios.Select(sc =>
                (Node)MutedText($"• {sc.Name} ({sc.Steps.Count} step(s))")).ToArray();
            children.Add(Card("Scenarios Ready", "Click 'Test' in the top bar to run in-memory TestOS verification.")[
                VStack(Space.Xs, previewRows)
            ]);
        }

        children.Add(
            MultilineField($"BDD Test ({behavior.FeatureFileName})", "Feature: ...\n\n  Scenario: ...\n    Given ...\n    When ...\n    Then ...")
                .Key("behavior-feature-editor")
                .Value(behavior.FeatureText)
                .Description("Plain-English Given/When/Then BDD test verified in-memory on TestOS.")
                .SendsOnChange(new CreatorEditBehaviorFeature(behavior.ScriptId)));

        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderScenarioRunCard(CreatorScenarioRunReport report)
    {
        var status = report.Passed ? StatusKind.Done : StatusKind.Error;
        var summaryLabel = string.Create(
            CultureInfo.InvariantCulture,
            $"{report.PassedCount}/{report.TotalCount} Passed · {report.ElapsedMs:0.0}ms");

        var scenarioNodes = new List<Node>(report.Scenarios.Length);
        foreach (var sc in report.Scenarios)
        {
            var stepNodes = sc.Steps.Select(step =>
            {
                var mark = step.Passed ? "✓" : "✗";
                var text = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{mark} {step.Keyword} {step.Text} ({step.ElapsedMs:0.0}ms)");
                return (Node)(step.Passed ? MutedText(text) : Text($"{text} — {step.FailureMessage}"));
            }).ToArray();

            var traceLine = sc.CausalTrace.Length > 0
                ? (Node)HStack(Space.Xs, [.. sc.CausalTrace.Distinct(StringComparer.Ordinal).Select(sig => StatusPill(StatusKind.Idle, sig))])
                : MutedText("No signals journaled.");

            scenarioNodes.Add(Card(
                $"{(sc.Passed ? "✓" : "✗")} {sc.ScenarioName}",
                string.Create(CultureInfo.InvariantCulture, $"{sc.ElapsedMs:0.0}ms · {sc.Steps.Length} step(s)"))[
                VStack(Space.Xs, stepNodes),
                traceLine
            ]);
        }

        return Card($"Test Results · {report.FeatureName}", summaryLabel)[
            HStack(Space.Xs)[
                StatusPill(status, report.Passed ? "All Passed" : $"{report.FailedCount} Failed"),
                StatusPill(StatusKind.Idle, string.Create(CultureInfo.InvariantCulture, $"{report.ElapsedMs:0.0}ms"))
            ],
            VStack(Space.Xs, [.. scenarioNodes])
        ];
    }

    private static Node RenderBehaviorScriptPane(CreatorWorkspaceState state, CreatorBehaviorEntry behavior)
    {
        if (state.ShowScriptEditor)
        {
            return MultilineField($"C# Skill ({behavior.FileName})", "// await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct)) { ... }")
                .Key("behavior-script-editor")
                .Value(behavior.CSharpSource)
                .Description("Reactive C# skill using Brain.On<TSignal>(twin?) and Brain.Get<TContract>(key).")
                .SendsOnChange(new CreatorEditBehaviorScript(behavior.ScriptId));
        }

        return CodeBlock(behavior.FileName, behavior.CSharpSource, "csharp", maxHeight: 520);
    }

    private static Node RenderMarketplaceSkillStage(CreatorWorkspaceState state)
    {
        if (state.SelectedMarketplaceSkill is not { } bundle)
        {
            return Empty(
                "Browse Marketplace Skills",
                state.MarketplaceSkills.Length == 0
                    ? "No skills have been published yet. Open any skill in 'My Skills' and click 'Publish' to share it."
                    : "Select a skill package from the Marketplace list on the left to inspect its C# code, BDD test, and install it in one click.");
        }

        var manifest = bundle.Manifest;
        var installed = state.InstalledMarketplaceSkills.FirstOrDefault(r =>
            string.Equals(r.ExperienceId, manifest.ExperienceId, StringComparison.OrdinalIgnoreCase));
        var isInstalled = installed is not null;
        var hasUpdate = isInstalled && (!string.Equals(installed!.Sha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase)
            || AppVersions.Compare(manifest.Version, installed.Version) > 0);
        var awaitingApproval = string.Equals(state.PendingMarketplaceConsentId, manifest.ExperienceId, StringComparison.OrdinalIgnoreCase);

        var actions = new List<Node>();
        if (!isInstalled || hasUpdate)
        {
            actions.Add(PrimaryButton(hasUpdate ? "Update Skill" : "Install Skill", "download")
                .Key($"creator:install-mkt:{manifest.ExperienceId}")
                .Small()
                .Sends(new CreatorInstallMarketplaceSkill(manifest.ExperienceId))
                .ToButton());
        }

        if (isInstalled)
        {
            var firstScriptId = installed!.MountedScripts.FirstOrDefault() ?? bundle.Scripts.FirstOrDefault()?.ScriptId;
            if (!string.IsNullOrWhiteSpace(firstScriptId))
            {
                actions.Add(Button("Open in My Skills", "code")
                    .Key($"creator:open-installed:{firstScriptId}")
                    .Small()
                    .Sends(new CreatorSelectBehavior(firstScriptId))
                    .ToButton());
            }

            actions.Add(DangerButton("Uninstall", "trash-2")
                .Key($"creator:uninstall-mkt:{manifest.ExperienceId}")
                .Small()
                .Sends(new CreatorUninstallMarketplaceSkill(manifest.ExperienceId))
                .ToButton());
        }

        var contractPills = bundle.RequiredContracts.Length > 0
            ? bundle.RequiredContracts.Select(static c => (Node)StatusPill(StatusKind.Working, $"Uses: {c}")).ToArray()
            : [StatusPill(StatusKind.Idle, "No external twins")];

        var sections = new List<Node>
        {
            HeaderBar(manifest.Title, $"{manifest.ExperienceId} · v{manifest.Version}", [.. actions]),
            Text(string.IsNullOrWhiteSpace(manifest.Summary) ? "No description provided." : manifest.Summary),
            Toolbar([
                StatusPill(isInstalled ? (hasUpdate ? StatusKind.NeedsYou : StatusKind.Done) : StatusKind.Idle,
                    hasUpdate ? "Update Available" : isInstalled ? $"Installed (v{installed!.Version})" : "Not Installed"),
                .. contractPills,
                FlexSpacer(),
                StatusPill(StatusKind.Idle, $"SHA · {ShortSha(bundle.Sha256, 12)}"),
            ]),
        };

        if (awaitingApproval)
        {
            var contractsText = bundle.RequiredContracts.Length == 0
                ? "Local workspace only (no external connectors)"
                : string.Join(", ", bundle.RequiredContracts);
            sections.Add(Card(
                hasUpdate ? $"Approve Update · {manifest.Title}" : $"Approve Install · {manifest.Title}",
                $"Publisher: {manifest.Publisher} · Works through: {contractsText}")[
                HStack(Space.Sm)[
                    PrimaryButton(hasUpdate ? "Approve & Update Skill" : "Approve & Install Skill", "shield-check")
                        .Key($"creator:confirm-install-mkt:{manifest.ExperienceId}")
                        .Small()
                        .Sends(new CreatorInstallMarketplaceSkill(manifest.ExperienceId, bundle.Sha256))
                        .ToButton(),
                    GhostButton("Cancel")
                        .Key("creator:cancel-install-mkt")
                        .Small()
                        .Sends(new CreatorInstallMarketplaceSkill(manifest.ExperienceId, "cancel"))
                        .ToButton()
                ]
            ]);
        }

        foreach (var script in bundle.Scripts)
        {
            sections.Add(CodeBlock(script.ScriptId + ".cs", script.Source, language: "csharp", maxHeight: 280));
        }

        foreach (var feature in bundle.FeatureFiles)
        {
            sections.Add(CodeBlock(feature.Path, feature.Content, language: "gherkin", maxHeight: 220));
        }

        return VStack(Space.Md, [.. sections]);
    }

    private static Node RenderShareSheet(CreatorWorkspaceState state)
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
        var previewDigest = selectedEntries.Length > 0
            ? CreatorBehaviorCatalog.BuildExperienceBundle(
                publisher,
                experienceId,
                version,
                sheet.Title,
                sheet.Description,
                selectedEntries,
                sheet.RequiredRights).Sha256
            : string.Empty;

        var scriptToggles = behaviors.Select(b =>
        {
            var active = included.Contains(b.ScriptId);
            return (Node)(active ? PrimaryButton($"✓ {b.ScriptId}", "check") : GhostButton($"+ {b.ScriptId}", "plus"))
                .Key($"share-toggle:{b.ScriptId}")
                .Small()
                .Style(OsMixStyles.FilterPill(active))
                .Sends(new CreatorShareSheetStep(Action: $"toggle:{b.ScriptId}"));
        }).ToArray();

        var bodyItems = new List<Node>
        {
            HStack(Space.Sm)[
                TextField("Publisher", "local")
                    .Key("share-field-publisher")
                    .Value(sheet.PublisherHandle)
                    .SendsOnChange(new CreatorEditShareField("publisher")),
                TextField("Skill Package ID", "my-skill")
                    .Key("share-field-experience")
                    .Value(sheet.ExperienceId)
                    .SendsOnChange(new CreatorEditShareField("experience-id")),
                TextField("Version", "1.0.0")
                    .Key("share-field-version")
                    .Value(sheet.Version)
                    .SendsOnChange(new CreatorEditShareField("version"))
            ],
            TextField("Title", "My Skill")
                .Key("share-field-title")
                .Value(sheet.Title)
                .SendsOnChange(new CreatorEditShareField("title")),
            MultilineField("Summary", "What does this skill do?")
                .Key("share-field-description")
                .Value(sheet.Description)
                .SendsOnChange(new CreatorEditShareField("description")),
            SectionHeader("Included Skills (.cs + .feature)"),
            HStack(Space.Xs, scriptToggles),
            MutedText(string.IsNullOrWhiteSpace(previewDigest)
                ? "Select at least one skill before publishing."
                : $"Bundle SHA-256: {ShortSha(previewDigest, 16)}"),
        };

        if (!string.IsNullOrWhiteSpace(sheet.PublishedPostId))
        {
            bodyItems.Add(Banner(
                "Skill Published to Marketplace",
                $"Published '{sheet.FullHandle}' (Post: {sheet.PublishedPostId}, SHA: {ShortSha(sheet.PublishedDigest, 12)}).",
                tone: "done"));
        }

        bodyItems.Add(HStack(Space.Xs)[
            GhostButton("Close", "x")
                .Key("share-close")
                .Small()
                .Sends(new CreatorShareSheetStep(Action: "close")),
            FlexSpacer(),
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
        ]);

        return VStack(Space.Md)[
            HeaderBar("Publish Skill to Marketplace", $"{sheet.FullHandle} · v{sheet.Version}"),
            !string.IsNullOrWhiteSpace(sheet.Error)
                ? Banner("Publish Error", sheet.Error, tone: "error")
                : new Spacer(0),
            Card("Skill Package", "Share this skill and its BDD test so anyone can install it from Marketplace.")[
                VStack(Space.Sm, [.. bodyItems])
            ]
        ];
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
