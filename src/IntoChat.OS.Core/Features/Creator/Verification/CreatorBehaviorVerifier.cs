using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Pure UI Kit / Gherkin summary helpers and sandbox-backed scenario verifier for Creator v2.
/// Delegates Reqnroll/Gherkin <see cref="InMemoryFeatureRunner"/> execution over <see cref="IRoslynSandboxBridge"/>
/// so <c>IntoChat.OS.Core</c> has zero compile/runtime dependency on <c>DigitalBrain.Testing.Bdd</c> or <c>DigitalBrain.Simulation</c>.
/// </summary>
public static class CreatorBehaviorVerifier
{
    /// <summary>
    /// Canonical first-party IntoChat OS UI Kit guidance surfaced in Creator Skills Studio,
    /// <c>@ino</c> authoring prompts, and verified by <see cref="InspectUiKitConventions"/>.
    /// </summary>
    public const string UiKitAuthoringGuidance =
        "UI Kit: SoftButton (ButtonVariant.Soft) · DangerPrimaryButton (ButtonVariant.DangerPrimary) · InlineSaveField · KeyCap / .Shortcut(\"⌘K\") · locked/lockedReason Toggle · StatusChip(StatusKind.*, label) (icons + words, never color dots).";

    /// <summary>
    /// Audits C# skill or micro-app source against IntoChat OS <c>DESIGN.md</c> &amp; UI Kit guardrails,
    /// flagging color-only status dot anti-patterns (raw colored circle glyphs without <c>StatusChip</c>/<c>StatusPill</c>/<c>StatusWord</c>).
    /// </summary>
    public static string[] InspectUiKitConventions(string? csharpSource)
    {
        if (string.IsNullOrWhiteSpace(csharpSource))
        {
            return [];
        }

        var violations = new List<string>();
        string[] forbiddenColorDots = ["🟢", "🔴", "🟡", "🟠", "🔵", "🟣"];
        foreach (var dot in forbiddenColorDots)
        {
            if (csharpSource.Contains(dot, StringComparison.Ordinal))
            {
                violations.Add($"DESIGN.md violation: replace color-only status dot '{dot}' with Kit.StatusChip(StatusKind.*, label) (icons + words, never color dots).");
            }
        }

        // Flag raw Unicode status dot literals like "\"● Online\"" or "\"● \"" when StatusChip/StatusPill/StatusWord is available.
        if (Regex.IsMatch(csharpSource, @"""\s*[●•]\s+(?:Online|Offline|Connected|Disconnected|Running|Stopped|Error|Healthy|Ready)\b", RegexOptions.CultureInvariant))
        {
            violations.Add("DESIGN.md violation: replace color/bullet status dot literal with Kit.StatusChip(StatusKind.*, label) or Kit.StatusWord(StatusKind.*, label).");
        }

        return [.. violations];
    }

    /// <summary>
    /// Lists the upgraded first-party <c>IntoChat.OS.UI.Kit</c> &amp; <c>ScreenControlKit</c> controls
    /// detected in <paramref name="csharpSource"/>.
    /// </summary>
    public static string[] DetectUiKitControls(string? csharpSource)
    {
        if (string.IsNullOrWhiteSpace(csharpSource))
        {
            return [];
        }

        (string Token, string Name)[] probes =
        [
            ("SoftButton", "SoftButton"),
            ("ButtonVariant.Soft", "SoftButton"),
            ("DangerPrimaryButton", "DangerPrimaryButton"),
            ("ButtonVariant.DangerPrimary", "DangerPrimaryButton"),
            ("LinkButton", "LinkButton"),
            ("ButtonVariant.Link", "LinkButton"),
            ("InlineSaveField", "InlineSaveField"),
            (".InlineSave(", "InlineSaveField"),
            ("KeyCap", "KeyCap"),
            (".Shortcut(", "Shortcut"),
            ("Shortcut:", "Shortcut"),
            ("StatusChip", "StatusChip"),
            ("StatusPill", "StatusPill"),
            ("StatusWord", "StatusWord"),
            ("Locked:", "LockedToggle"),
            ("locked:", "LockedToggle"),
        ];

        var found = new List<string>();
        foreach (var (token, name) in probes)
        {
            if (csharpSource.Contains(token, StringComparison.Ordinal) && !found.Contains(name, StringComparer.Ordinal))
            {
                found.Add(name);
            }
        }

        return [.. found];
    }

    /// <summary>
    /// Counts the Gherkin scenario blocks in <paramref name="featureText"/> without loading Reqnroll/Simulation.
    /// </summary>
    public static int CountScenarios(string? featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText))
        {
            return 0;
        }

        var count = 0;
        var inDocString = false;
        foreach (var rawLine in featureText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith("\"\"\"", StringComparison.Ordinal))
            {
                inDocString = !inDocString;
                continue;
            }

            if (inDocString || trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (trimmed.StartsWith("Scenario:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Scenario Outline:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Scenario Template:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Example:", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    public static async Task<CreatorScenarioRunReport> RunAsync(
        string scriptId,
        string featureText,
        string csharpSource,
        BehaviorCapabilities capabilities,
        CancellationToken ct = default,
        ILogger? logger = null,
        IRoslynSandboxBridge? roslynBridge = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ArgumentNullException.ThrowIfNull(capabilities);

        var totalWatch = Stopwatch.StartNew();
        var scenarioCount = CountScenarios(featureText);

        if (scenarioCount == 0)
        {
            totalWatch.Stop();
            const string error = "No Gherkin Scenario blocks were found in the .feature specification.";
            var synthetic = new CreatorScenarioResult(
                "Specification validation",
                Passed: false,
                ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
                FailureMessage: error,
                Steps: [new CreatorStepResult("Given", "a valid .feature specification", 1, false, 0, error)],
                CausalTrace: []);
            return new CreatorScenarioRunReport(
                scriptId,
                ExtractFeatureName(featureText),
                Passed: false,
                TotalCount: 1,
                PassedCount: 0,
                FailedCount: 1,
                ElapsedMs: synthetic.ElapsedMs,
                Summary: $"✗ Specification validation ({error})",
                Scenarios: [synthetic]);
        }

        if (!capabilities.IsValid)
        {
            totalWatch.Stop();
            var compileFailure = capabilities.ValidationErrors.Length > 0
                ? string.Join("; ", capabilities.ValidationErrors)
                : "Behavior script failed Roslyn/sandbox compilation.";
            var failed = new CreatorScenarioResult(
                "Compilation validation",
                Passed: false,
                ElapsedMs: 0,
                FailureMessage: compileFailure,
                Steps: [new CreatorStepResult("Given", "a valid C# behavior script", 1, false, 0, compileFailure)],
                CausalTrace: []);
            return new CreatorScenarioRunReport(
                scriptId,
                ExtractFeatureName(featureText),
                Passed: false,
                TotalCount: 1,
                PassedCount: 0,
                FailedCount: 1,
                ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
                Summary: $"✗ Compilation validation: {compileFailure}",
                Scenarios: [failed]);
        }

#if DEBUG
        var bridge = roslynBridge ?? IRoslynSandboxBridge.TestDefault;
#else
        var bridge = roslynBridge;
#endif
        if (bridge is null)
        {
            totalWatch.Stop();
            const string error = "No IRoslynSandboxBridge is configured to run Gherkin .feature scenarios.";
            var missingBridge = new CreatorScenarioResult(
                "Sandbox verifier availability",
                Passed: false,
                ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
                FailureMessage: error,
                Steps: [new CreatorStepResult("Given", "an active IntoChat.OS.Sandbox verifier", 1, false, 0, error)],
                CausalTrace: []);
            return new CreatorScenarioRunReport(
                scriptId,
                ExtractFeatureName(featureText),
                Passed: false,
                TotalCount: 1,
                PassedCount: 0,
                FailedCount: 1,
                ElapsedMs: missingBridge.ElapsedMs,
                Summary: $"✗ Sandbox verifier availability ({error})",
                Scenarios: [missingBridge]);
        }

        _ = logger;
        var wire = await bridge.VerifySkillAsync(
            new VerifySkillWireRequest(
                scriptId,
                csharpSource ?? string.Empty,
                featureText ?? string.Empty,
                capabilities.SubscribedSignals),
            ct).ConfigureAwait(false);
        totalWatch.Stop();

        var scenarios = wire.Scenarios.Select(static s => new CreatorScenarioResult(
            s.ScenarioName,
            s.Passed,
            s.ElapsedMs,
            s.FailureMessage,
            s.Steps.Select(static st => new CreatorStepResult(
                st.Keyword,
                st.Text,
                st.LineNumber,
                st.Passed,
                st.ElapsedMs,
                st.FailureMessage)).ToArray(),
            s.CausalTrace)).ToArray();

        return new CreatorScenarioRunReport(
            ScriptId: wire.ScriptId,
            FeatureName: wire.FeatureName,
            Passed: wire.Passed,
            TotalCount: wire.TotalCount,
            PassedCount: wire.PassedCount,
            FailedCount: wire.FailedCount,
            ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
            Summary: wire.Summary,
            Scenarios: scenarios);
    }

    private static string ExtractFeatureName(string? featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText))
        {
            return "Untitled Feature";
        }

        foreach (var rawLine in featureText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith("Feature:", StringComparison.OrdinalIgnoreCase))
            {
                var name = trimmed["Feature:".Length..].Trim();
                return name.Length > 0 ? name : "Untitled Feature";
            }
        }

        return "Untitled Feature";
    }
}
