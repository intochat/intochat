using System.Diagnostics;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

public static partial class CreatorBehaviorVerifier
{
    public const string UiKitAuthoringGuidance =
        "UI Kit: SoftButton (ButtonVariant.Soft) · DangerPrimaryButton (ButtonVariant.DangerPrimary) · InlineSaveField · KeyCap / .Shortcut(\"⌘K\") · locked/lockedReason Toggle · StatusChip(StatusKind.*, label) (icons + words, never color dots).";

    [GeneratedRegex(@"""\s*[●•]\s+(?:Online|Offline|Connected|Disconnected|Running|Stopped|Error|Healthy|Ready)\b", RegexOptions.CultureInvariant)]
    private static partial Regex UnicodeStatusDotPattern();

    private static readonly (string Token, string Name)[] UiKitProbes =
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

    public static string[] InspectUiKitConventions(string? csharpSource)
    {
        if (string.IsNullOrWhiteSpace(csharpSource)) { return []; }
        var violations = new List<string>();
        string[] forbiddenColorDots = ["🟢", "🔴", "🟡", "🟠", "🔵", "🟣"];
        foreach (var dot in forbiddenColorDots)
        {
            if (csharpSource.Contains(dot, StringComparison.Ordinal))
            {
                violations.Add($"DESIGN.md violation: replace color-only status dot '{dot}' with Kit.StatusChip(StatusKind.*, label) (icons + words, never color dots).");
            }
        }
        if (UnicodeStatusDotPattern().IsMatch(csharpSource))
        {
            violations.Add("DESIGN.md violation: replace color/bullet status dot literal with Kit.StatusChip(StatusKind.*, label) or Kit.StatusWord(StatusKind.*, label).");
        }
        return [.. violations];
    }

    public static string[] DetectUiKitControls(string? csharpSource)
    {
        if (string.IsNullOrWhiteSpace(csharpSource)) { return []; }
        var found = new List<string>();
        foreach (var (token, name) in UiKitProbes)
        {
            if (csharpSource.Contains(token, StringComparison.Ordinal) && !found.Contains(name, StringComparer.Ordinal))
            {
                found.Add(name);
            }
        }
        return [.. found];
    }

    public static int CountScenarios(string? featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText)) { return 0; }
        var count = 0;
        var inDocString = false;
        foreach (var rawLine in featureText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith("\"\"\"", StringComparison.Ordinal)) { inDocString = !inDocString; continue; }
            if (inDocString || trimmed.Length == 0 || trimmed.StartsWith('#')) { continue; }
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
        if (ValidatePreconditions(scriptId, featureText, capabilities, totalWatch) is { } failureReport)
        {
            return failureReport;
        }
        var bridge = ResolveBridge(roslynBridge);
        if (bridge is null)
        {
            return BuildSingleFailureReport(
                scriptId, featureText, totalWatch, "Sandbox verifier availability",
                "an active IntoChat.OS.Sandbox verifier", "No IRoslynSandboxBridge is configured to run Gherkin .feature scenarios.");
        }
        _ = logger;
        var wire = await bridge.VerifySkillAsync(
            new VerifySkillWireRequest(scriptId, csharpSource ?? string.Empty, featureText ?? string.Empty, capabilities.SubscribedSignals),
            ct).ConfigureAwait(false);
        totalWatch.Stop();
        return MapWireReport(wire, Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2));
    }

    private static CreatorScenarioRunReport? ValidatePreconditions(
        string scriptId, string featureText, BehaviorCapabilities capabilities, Stopwatch watch)
    {
        if (CountScenarios(featureText) == 0)
        {
            return BuildSingleFailureReport(scriptId, featureText, watch, "Specification validation",
                "a valid .feature specification", "No Gherkin Scenario blocks were found in the .feature specification.");
        }
        if (!capabilities.IsValid)
        {
            var err = capabilities.ValidationErrors.Length > 0
                ? string.Join("; ", capabilities.ValidationErrors)
                : "Behavior script failed Roslyn/sandbox compilation.";
            return BuildSingleFailureReport(scriptId, featureText, watch, "Compilation validation", "a valid C# behavior script", err);
        }
        return null;
    }

    private static IRoslynSandboxBridge? ResolveBridge(IRoslynSandboxBridge? roslynBridge)
    {
#if DEBUG
        return roslynBridge ?? IRoslynSandboxBridge.TestDefault;
#else
        return roslynBridge;
#endif
    }

    private static CreatorScenarioRunReport BuildSingleFailureReport(
        string scriptId, string featureText, Stopwatch watch, string title, string stepText, string error)
    {
        watch.Stop();
        var elapsed = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        var scenario = new CreatorScenarioResult(
            title, false, elapsed, error,
            [new CreatorStepResult("Given", stepText, 1, false, 0, error)], []);
        return new CreatorScenarioRunReport(
            scriptId, ExtractFeatureName(featureText), false, 1, 0, 1, elapsed, $"✗ {title}: {error}", [scenario]);
    }

    private static CreatorScenarioRunReport MapWireReport(VerifySkillWireResponse wire, double elapsedMs)
    {
        var scenarios = wire.Scenarios.Select(static s => new CreatorScenarioResult(
            s.ScenarioName, s.Passed, s.ElapsedMs, s.FailureMessage,
            s.Steps.Select(static st => new CreatorStepResult(st.Keyword, st.Text, st.LineNumber, st.Passed, st.ElapsedMs, st.FailureMessage)).ToArray(),
            s.CausalTrace)).ToArray();
        return new CreatorScenarioRunReport(
            wire.ScriptId, wire.FeatureName, wire.Passed, wire.TotalCount, wire.PassedCount, wire.FailedCount, elapsedMs, wire.Summary, scenarios);
    }

    private static string ExtractFeatureName(string? featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText)) { return "Untitled Feature"; }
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
