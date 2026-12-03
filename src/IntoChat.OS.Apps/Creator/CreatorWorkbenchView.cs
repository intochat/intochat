using System.Globalization;
using DigitalBrain.Testing.Bdd;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Creator v2 Center Split Workbench (Plain-English Reqnroll <c>.feature</c> Specification + C# Behavior Script &amp; AST Capabilities)
/// and the 3-step Experience Packaging &amp; Share Sheet.
/// </summary>
public static class CreatorWorkbenchView
{
    public static Node RenderWorkbench(CreatorWorkspaceState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.ShareSheet.IsOpen)
        {
            return RenderShareSheet(state);
        }

        var behavior = state.ActiveBehavior ?? CreatorBehaviorCatalog.BuiltInBehaviors()[0];
        var parsedFeature = CreatorBehaviorVerifier.ParseFeature(behavior.FeatureText);

        var mountPill = behavior.IsMounted
            ? StatusPill(
                behavior.MountStatus == BehaviorMountStatus.Faulted ? StatusKind.Error : StatusKind.Done,
                $"{behavior.MountStatus?.ToString() ?? "Mounted"} · {ShortSha(behavior.MountedSha256 ?? behavior.Sha256)}")
            : !string.IsNullOrWhiteSpace(state.PendingMountConsentPlanId)
                && string.Equals(state.PendingMountConsentScriptId, behavior.ScriptId, StringComparison.Ordinal)
                ? StatusPill(StatusKind.NeedsYou, "Needs Owner Consent")
                : StatusPill(StatusKind.Idle, $"{behavior.Origin} · {ShortSha(behavior.Sha256)}");

        var headerActions = new List<Node>
        {
            mountPill,
            GhostButton(state.ShowScriptEditor ? "Hide C# Script" : "Show C# Script", "code")
                .Key("behavior-toggle-script")
                .Small()
                .Sends(new CreatorToggleScriptEditor(!state.ShowScriptEditor)),
        };

        if (behavior.IsMounted)
        {
            headerActions.Add(
                GhostButton("Unmount", "power-off")
                    .Key($"behavior-unmount:{behavior.ScriptId}")
                    .Small()
                    .Sends(new CreatorUnmountBehavior(behavior.ScriptId)));
        }

        var header = HeaderBar(
            behavior.ScriptId,
            $"Experience: {behavior.ExperienceId} · {parsedFeature.Scenarios.Count} scenario(s)",
            [.. headerActions]);

        var pane1 = RenderFeatureSpecPane(behavior, parsedFeature, state.LastScenarioRun);
        var pane2 = RenderBehaviorScriptPane(state, behavior);

        return VStack(Space.Md)[
            header,
            Split(pane1, pane2, leadingExtent: 460, gap: Space.Md)
        ];
    }

    private static Node RenderFeatureSpecPane(
        CreatorBehaviorEntry behavior,
        GherkinFeature parsedFeature,
        CreatorScenarioRunReport? lastRun)
    {
        var children = new List<Node>
        {
            HStack(Space.Xs)[
                SectionHeader("Plain-English Specification", behavior.FeatureFileName),
                FlexSpacer(),
                StatusPill(
                    parsedFeature.Scenarios.Count > 0 ? StatusKind.Done : StatusKind.NeedsYou,
                    string.Create(CultureInfo.InvariantCulture, $"{parsedFeature.Scenarios.Count} Scenario(s)"))
            ],
            MultilineField("Specification (.feature)", "Feature: ...\n\n  Scenario: ...\n    Given ...\n    When ...\n    Then ...")
                .Key("behavior-feature-editor")
                .Value(behavior.FeatureText)
                .Description("Edit plain-English Reqnroll Given/When/Then scenarios directly.")
                .SendsOnChange(new CreatorEditBehaviorFeature(behavior.ScriptId)),
        };

        if (lastRun is not null && string.Equals(lastRun.ScriptId, behavior.ScriptId, StringComparison.Ordinal))
        {
            children.Add(RenderScenarioRunCard(lastRun));
        }
        else if (parsedFeature.Scenarios.Count > 0)
        {
            var previewRows = parsedFeature.Scenarios.Select(sc =>
                (Node)MutedText($"• {sc.Name} ({sc.Steps.Count} step(s))")).ToArray();
            children.Add(Card("Scenarios Ready", "Click 'Run Scenarios' in the top bar for deterministic TestOS verification.")[
                VStack(Space.Xs, previewRows)
            ]);
        }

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

        return Card($"TestOS Verification · {report.FeatureName}", summaryLabel)[
            HStack(Space.Xs)[
                StatusPill(status, report.Passed ? "All Scenarios Passed" : $"{report.FailedCount} Failed"),
                StatusPill(StatusKind.Idle, string.Create(CultureInfo.InvariantCulture, $"{report.ElapsedMs:0.0}ms"))
            ],
            VStack(Space.Xs, [.. scenarioNodes])
        ];
    }

    private static Node RenderBehaviorScriptPane(CreatorWorkspaceState state, CreatorBehaviorEntry behavior)
    {
        var children = new List<Node>
        {
            HStack(Space.Xs)[
                SectionHeader("C# Behavior Script", behavior.FileName),
                FlexSpacer(),
                StatusPill(
                    behavior.IsValid ? StatusKind.Done : StatusKind.Error,
                    behavior.IsValid ? "AST Valid" : $"{behavior.ValidationErrors.Length} Error(s)")
            ],
        };

        if (state.ShowScriptEditor)
        {
            children.Add(
                MultilineField("C# Script (Brain.On<T>())", "// Subscribe via Brain.On<UserMessagePosted>(ct: ct)")
                    .Key("behavior-script-editor")
                    .Value(behavior.CSharpSource)
                    .Description("Compiled and capability-inspected by IBehaviorHost.InspectCapabilities.")
                    .SendsOnChange(new CreatorEditBehaviorScript(behavior.ScriptId)));
        }
        else
        {
            children.Add(CodeBlock(behavior.FileName, behavior.CSharpSource, "csharp", maxHeight: 260));
        }

        children.Add(RenderCapabilitiesCard(behavior));
        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderCapabilitiesCard(CreatorBehaviorEntry behavior)
    {
        var contractNodes = behavior.ScopedContracts.Length > 0
            ? behavior.ScopedContracts.Select(c => (Node)StatusPill(StatusKind.Working, c)).ToArray()
            : [MutedText("None (pure signal transform)")];

        var signalNodes = behavior.SubscribedSignals.Length > 0
            ? behavior.SubscribedSignals.Select(s => (Node)StatusPill(StatusKind.Done, s)).ToArray()
            : [MutedText("No Brain.On<TSignal>() subscriptions detected")];

        var rows = new List<Node>
        {
            HStack(Space.Xs)[
                StatusPill(StatusKind.Idle, $"SHA-256 · {ShortSha(behavior.Sha256, 12)}"),
                behavior.IsMounted
                    ? StatusPill(StatusKind.Done, $"Live Mounted ({behavior.ProcessedCount} handled)")
                    : StatusPill(StatusKind.Idle, "Not Mounted")
            ],
            SectionHeader("Scoped Contracts (Brain.Get<T>())"),
            HStack(Space.Xs, contractNodes),
            SectionHeader("Subscribed Signals (Brain.On<T>())"),
            HStack(Space.Xs, signalNodes),
        };

        if (behavior.PersonOnlyCalls.Length > 0)
        {
            rows.Add(SectionHeader("Owner [PersonOnly] Calls"));
            rows.Add(HStack(Space.Xs, [.. behavior.PersonOnlyCalls.Select(p => StatusPill(StatusKind.NeedsYou, p))]));
        }

        if (!behavior.IsValid && behavior.ValidationErrors.Length > 0)
        {
            rows.Add(Banner("Validation Errors", string.Join("\n", behavior.ValidationErrors), tone: "error"));
        }

        if (!string.IsNullOrWhiteSpace(behavior.LastError))
        {
            rows.Add(Banner("Runtime Fault", behavior.LastError, tone: "error"));
        }

        return Card("AST-Inferred Capabilities", "Extracted deterministically via IBehaviorHost.InspectCapabilities")[
            VStack(Space.Xs, [.. rows])
        ];
    }

    private static Node RenderShareSheet(CreatorWorkspaceState state)
    {
        var sheet = state.ShareSheet;
        var behaviors = state.Behaviors.Length > 0 ? state.Behaviors : CreatorBehaviorCatalog.BuiltInBehaviors();

        var stepTabs = HStack(Space.Xs)[
            StepButton(1, "1. Metadata & Handle", sheet.Step == 1),
            StepButton(2, "2. Scripts, Specs & Twin Rights", sheet.Step == 2),
            StepButton(3, "3. Package & Publish", sheet.Step == 3),
            FlexSpacer(),
            GhostButton("Close", "x")
                .Key("share-close")
                .Small()
                .Sends(new CreatorShareSheetStep(Action: "close"))
        ];

        Node stepBody = sheet.Step switch
        {
            2 => RenderShareStep2(sheet, behaviors),
            3 => RenderShareStep3(sheet, behaviors),
            _ => RenderShareStep1(sheet),
        };

        return VStack(Space.Md)[
            HeaderBar("Package & Share Experience", $"Handle: {sheet.FullHandle} · v{sheet.Version}"),
            stepTabs,
            !string.IsNullOrWhiteSpace(sheet.Error)
                ? Banner("Packaging Error", sheet.Error, tone: "error")
                : new Spacer(0),
            stepBody
        ];
    }

    private static Node StepButton(int step, string label, bool active)
        => (active ? PrimaryButton(label) : GhostButton(label))
            .Key($"share-step-{step}")
            .Small()
            .Sends(new CreatorShareSheetStep(Step: step));

    private static Node RenderShareStep1(CreatorShareSheetState sheet)
    {
        return Card("Step 1 · Metadata & Handle", "Choose the publisher/experience-id handle and display metadata.")[
            VStack(Space.Sm)[
                TextField("Publisher Handle", "local")
                    .Key("share-field-publisher")
                    .Value(sheet.PublisherHandle)
                    .SendsOnChange(new CreatorEditShareField("publisher")),
                TextField("Experience ID", "my-experience")
                    .Key("share-field-experience")
                    .Value(sheet.ExperienceId)
                    .SendsOnChange(new CreatorEditShareField("experience-id")),
                TextField("Title", "Custom Experience")
                    .Key("share-field-title")
                    .Value(sheet.Title)
                    .SendsOnChange(new CreatorEditShareField("title")),
                MultilineField("Description", "What does this Experience do?")
                    .Key("share-field-description")
                    .Value(sheet.Description)
                    .SendsOnChange(new CreatorEditShareField("description")),
                TextField("Version", "1.0.0")
                    .Key("share-field-version")
                    .Value(sheet.Version)
                    .SendsOnChange(new CreatorEditShareField("version")),
                HStack(Space.Xs)[
                    FlexSpacer(),
                    PrimaryButton("Next: Review Scripts & Rights", "arrow-right")
                        .Key("share-next")
                        .Small()
                        .Sends(new CreatorShareSheetStep(Action: "next"))
                ]
            ]
        ];
    }

    private static Node RenderShareStep2(CreatorShareSheetState sheet, CreatorBehaviorEntry[] behaviors)
    {
        var included = new HashSet<string>(sheet.IncludedScriptIds, StringComparer.Ordinal);
        var selectedEntries = behaviors.Where(b => included.Contains(b.ScriptId)).ToArray();
        var rights = selectedEntries.SelectMany(static b => b.ScopedContracts).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var signals = selectedEntries.SelectMany(static b => b.SubscribedSignals).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        var scriptButtons = behaviors.Select(b =>
        {
            var active = included.Contains(b.ScriptId);
            return (Node)(active ? PrimaryButton($"✓ {b.ScriptId}", "check") : GhostButton($"+ {b.ScriptId}", "plus"))
                .Key($"share-toggle:{b.ScriptId}")
                .Small()
                .Sends(new CreatorShareSheetStep(Action: $"toggle:{b.ScriptId}"));
        }).ToArray();

        return Card("Step 2 · Scripts, .feature Specs & Required Twin Rights", $"Selected {selectedEntries.Length} behavior(s) for {sheet.FullHandle}")[
            VStack(Space.Sm)[
                SectionHeader("Included Behaviors (.feature + .cs)"),
                VStack(Space.Xs, scriptButtons),
                SectionHeader("Required Twin Rights (ScopedContracts)"),
                HStack(Space.Xs, rights.Length > 0 ? [.. rights.Select(r => StatusPill(StatusKind.Working, r))] : [MutedText("No external Twin contracts required.")]),
                SectionHeader("Subscribed Brain Signals"),
                HStack(Space.Xs, signals.Length > 0 ? [.. signals.Select(s => StatusPill(StatusKind.Done, s))] : [MutedText("None")]),
                HStack(Space.Xs)[
                    Button("Back", "arrow-left")
                        .Key("share-back")
                        .Small()
                        .Sends(new CreatorShareSheetStep(Action: "back")),
                    FlexSpacer(),
                    PrimaryButton("Next: Package & Publish", "arrow-right")
                        .Key("share-next")
                        .Small()
                        .Sends(new CreatorShareSheetStep(Action: "next"))
                ]
            ]
        ];
    }

    private static Node RenderShareStep3(CreatorShareSheetState sheet, CreatorBehaviorEntry[] behaviors)
    {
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

        var items = new List<Node>
        {
            HStack(Space.Xs)[
                StatusPill(StatusKind.Idle, $"Handle: {sheet.FullHandle}"),
                StatusPill(StatusKind.Idle, $"v{sheet.Version}"),
                StatusPill(StatusKind.Done, $"{selectedEntries.Length} Script(s) + .feature Spec(s)")
            ],
            MutedText(string.IsNullOrWhiteSpace(previewDigest)
                ? "Select at least one behavior in Step 2 before publishing."
                : $"Bundle SHA-256: {ShortSha(previewDigest, 16)}"),
        };

        if (!string.IsNullOrWhiteSpace(sheet.PublishedPostId))
        {
            items.Add(Banner(
                "Experience Packaged & Published",
                $"Published '{sheet.FullHandle}' (Post: {sheet.PublishedPostId}, SHA: {ShortSha(sheet.PublishedDigest, 12)}).",
                tone: "done"));
        }

        items.Add(HStack(Space.Xs)[
            Button("Back", "arrow-left")
                .Key("share-back")
                .Small()
                .Sends(new CreatorShareSheetStep(Action: "back")),
            FlexSpacer(),
            PrimaryButton("Publish Experience Bundle", "package")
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

        return Card("Step 3 · Package & Publish Experience", sheet.Title)[
            VStack(Space.Sm, [.. items])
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
