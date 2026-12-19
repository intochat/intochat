using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

public static class CreatorWorkbenchView
{
    public static Node RenderWorkbench(CreatorWorkspaceState state, CreatorView.Children? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ShareSheet.IsOpen) { return CreatorShareSheetView.Render(state, controls); }

        var behavior = state.ActiveBehavior ?? CreatorBehaviorCatalog.BuiltInBehaviors()[0];
        var matchingReport = state.LastScenarioRun is { } r && string.Equals(r.ScriptId, behavior.ScriptId, StringComparison.Ordinal) ? r : null;
        var triggersText = behavior.SubscribedSignals.Length > 0 ? CreatorView.HumanizeSignalSubtitle(behavior.SubscribedSignals[0]) : "Manual trigger";
        var contractsText = behavior.ScopedContracts.Length > 0 ? $"Capabilities: {string.Join(", ", behavior.ScopedContracts)}" : "Local workspace scope";
        var stage = state.SkillTab switch
        {
            "spec" => RenderFeatureSpecPane(behavior, matchingReport),
            "split" => ResponsiveSplit(RenderBehaviorScriptPane(state, behavior), RenderFeatureSpecPane(behavior, matchingReport), leadingExtent: 460, gap: Space.Lg),
            _ => RenderBehaviorScriptPane(state, behavior),
        };
        var banners = BuildBanners(state, behavior);
        return WorkbenchPage(
            key: "creator-skills-workbench",
            title: behavior.DisplayName,
            subtitle: $"{triggersText} · {contractsText}",
            headerActions: BuildHeaderActions(behavior, matchingReport),
            toolbar: BuildWorkbenchToolbar(state, behavior, controls),
            banner: banners.Count switch { 0 => null, 1 => banners[0], _ => VStack(Space.Sm, [.. banners]) },
            stage: stage);
    }

    private static Node BuildWorkbenchToolbar(CreatorWorkspaceState state, CreatorBehaviorEntry behavior, CreatorView.Children? controls)
        => HStack(Space.Sm)[
            RenderSkillTabBar(state, behavior, CreatorBehaviorVerifier.CountScenarios(behavior.FeatureText), controls),
            FlexSpacer(),
            state.SkillTab is "code" or "split"
                ? GhostButton(state.ShowScriptEditor ? "Syntax View" : "Edit Code", state.ShowScriptEditor ? "eye" : "pencil")
                    .Key("behavior-toggle-editor").Small().Sends(new CreatorToggleScriptEditor(!state.ShowScriptEditor)).ToNode()
                : null
        ];

    private static Node BuildHeaderActions(CreatorBehaviorEntry behavior, CreatorScenarioRunReport? report)
    {
        var items = new List<Node>
        {
            report is not null
                ? StatusWord(report.Passed ? StatusKind.Done : StatusKind.Error,
                    string.Create(CultureInfo.InvariantCulture, $"{report.PassedCount}/{report.TotalCount} passed ({report.ElapsedMs:0.0} ms)"))
                : StatusWord(behavior.IsValid ? StatusKind.Done : StatusKind.Error,
                    behavior.IsValid ? "Verified" : string.Create(CultureInfo.InvariantCulture, $"{behavior.ValidationErrors.Length} Error(s)")),
        };
        if (behavior.IsMounted)
        {
            items.Add(GhostButton("Unmount", "power-off").Key($"behavior-unmount:{behavior.ScriptId}").Small().Sends(new CreatorUnmountBehavior(behavior.ScriptId)).ToNode());
        }
        return HStack(Space.Sm, [.. items]);
    }

    private static List<Node> BuildBanners(CreatorWorkspaceState state, CreatorBehaviorEntry behavior)
    {
        var banners = new List<Node>();
        if (state.ShowTelemetryDrawer) { banners.Add(CreatorView.TelemetryDrawer(state, behavior.ScriptId, behavior.ExperienceId)); }
        if (behavior.PendingRevision is { } pending) { banners.Add(RenderPendingSkillApprovalGate(behavior, pending)); }
        if (!behavior.IsValid && behavior.ValidationErrors.Length > 0)
        {
            banners.Add(Banner("Compilation Errors", string.Join("\n", behavior.ValidationErrors), tone: "error"));
        }
        if (!string.IsNullOrWhiteSpace(behavior.LastError)) { banners.Add(Banner("Runtime Error", behavior.LastError, tone: "error")); }
        var uiKitViolations = CreatorBehaviorVerifier.InspectUiKitConventions(behavior.CSharpSource);
        if (uiKitViolations.Length > 0) { banners.Add(Banner("UI Kit Guardrail", string.Join("\n", uiKitViolations), tone: "warn")); }
        return banners;
    }

    private static Node RenderPendingSkillApprovalGate(CreatorBehaviorEntry behavior, PendingSkillRevision pending)
    {
        var currentVer = string.Create(CultureInfo.InvariantCulture, $"v{Math.Max(1, behavior.Version)}");
        var nextVer = string.Create(CultureInfo.InvariantCulture, $"v{Math.Max(1, behavior.Version) + 1}");
        var requestedContracts = pending.UnconsentedContracts.Length > 0 ? string.Join(", ", pending.UnconsentedContracts)
            : (pending.ScopedContracts.Length > 0 ? string.Join(", ", pending.ScopedContracts) : "Local workspace only");
        var prevContracts = behavior.ConsentedContracts is { Length: > 0 } prev ? string.Join(", ", prev)
            : (behavior.ScopedContracts.Length > 0 ? string.Join(", ", behavior.ScopedContracts) : "None");
        var verificationText = pending.Verification is { } v
            ? (v.Passed ? string.Create(CultureInfo.InvariantCulture, $"{v.PassedScenarios}/{v.TotalScenarios} passed ({v.ElapsedMs:0.0} ms)")
                : string.Create(CultureInfo.InvariantCulture, $"{v.FailedScenarios} failed · {v.Summary}"))
            : "Verified AST & compilation";

        List<ApprovalRowNode> rows = [
            new("Version", currentVer, nextVer),
            new("SHA-256 Digest", ShortSha(behavior.MountedSha256 ?? behavior.Sha256, 12), ShortSha(pending.Sha256, 12)),
            new("Twin Contracts", prevContracts, requestedContracts, Warn: pending.UnconsentedContracts.Length > 0),
            new("Verification", "", verificationText, Warn: pending.Verification is { Passed: false }),
        ];
        return VStack(Space.Xs)[
            ApprovalCard($"pending-skill-gate:{behavior.ScriptId}", $"skill-rev:{behavior.ScriptId}:{ShortSha(pending.Sha256, 8)}",
                $"Pending Self-Programming Update · {behavior.DisplayName}",
                "@ino staged a verified C# skill revision requesting owner capability consent before hot-mounting.",
                rows, valueLabel: "Proposed Revision", systemName: "Ino", status: "pending", icon: "shield-alert", capabilityLabel: "Skill Consent"),
            CodeFeatureBlock($"{behavior.FileName} (staged revision)", pending.CSharpSource, "csharp", maxHeight: 220)
        ];
    }

    private static Node RenderSkillTabBar(CreatorWorkspaceState state, CreatorBehaviorEntry behavior, int scenarioCount, CreatorView.Children? controls)
    {
        var specLabel = scenarioCount > 0 ? string.Create(CultureInfo.InvariantCulture, $"{behavior.FeatureFileName} ({scenarioCount})") : behavior.FeatureFileName;
        if (controls?.TabStrip(CreatorView.SkillTabsKey, new TabStripProps([
            new("code", behavior.FileName, Icon: "code"),
            new("spec", behavior.FeatureFileName, Icon: "check-square", Badge: scenarioCount > 0 ? string.Create(CultureInfo.InvariantCulture, $"{scenarioCount}") : null),
            new("split", "Split", Icon: "columns-2"),
        ], AutomationName: "Skill files", SelectedId: state.SkillTab)) is { } tabStrip) { return tabStrip; }

        return HStack(Space.Xs)[
            SkillTabButton("code", behavior.FileName, state.SkillTab == "code"),
            SkillTabButton("spec", specLabel, state.SkillTab == "spec"),
            SkillTabButton("split", "Split", state.SkillTab == "split")
        ];
    }

    private static Node SkillTabButton(string tabId, string label, bool active)
        => GhostButton(label).Key($"skill-tab:{tabId}").Small().Style(OsMixStyles.FilterPill(active)).Sends(new CreatorSelectSkillTab(tabId));

    private static Node RenderBehaviorScriptPane(CreatorWorkspaceState state, CreatorBehaviorEntry behavior)
        => state.ShowScriptEditor
            ? MultilineField(behavior.FileName, "/" + "/ await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct)) { ... }")
                .Key("behavior-script-editor").NoLabel().Value(behavior.CSharpSource).SendsOnChange(new CreatorEditBehaviorScript(behavior.ScriptId))
            : CodeFeatureBlock(behavior.FileName, behavior.CSharpSource, "csharp", maxHeight: 720);

    private static Node RenderFeatureSpecPane(CreatorBehaviorEntry behavior, CreatorScenarioRunReport? lastRun)
    {
        var children = new List<Node>();
        if (lastRun is not null)
        {
            children.Add(lastRun.Passed
                ? Banner("All Scenarios Passed", string.Create(CultureInfo.InvariantCulture, $"{lastRun.PassedCount}/{lastRun.TotalCount} verified in {lastRun.ElapsedMs:0.0} ms on TestOS."), tone: "done")
                : Banner(string.Create(CultureInfo.InvariantCulture, $"{lastRun.FailedCount} Scenario(s) Failed"),
                    string.Join("\n", lastRun.Scenarios.Where(static s => !s.Passed).Select(static s => $"{s.ScenarioName}: {s.Steps.FirstOrDefault(static st => !st.Passed)?.FailureMessage ?? "Failed"}")),
                    tone: "error"));
        }
        children.Add(MultilineField(behavior.FeatureFileName, "Feature: ...\n\n  Scenario: ...\n    Given ...\n    When ...\n    Then ...")
            .Key("behavior-feature-editor").NoLabel().Value(behavior.FeatureText).SendsOnChange(new CreatorEditBehaviorFeature(behavior.ScriptId)));
        return VStack(Space.Sm, [.. children]);
    }

    internal static string ShortSha(string? sha, int length = 8)
        => string.IsNullOrWhiteSpace(sha) ? "none" : (sha.Length <= length ? sha : sha[..length]);
}
