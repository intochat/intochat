using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Log;
using IntoChat.OS.Modules.Microsoft.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

internal sealed class EngineerUiAuditor(IServiceProvider? services, ILogger logger)
{
    private static readonly HashSet<string> KeyedUiNodeKinds = new(StringComparer.Ordinal)
    {
        "appShell", "button", "iconButton", "field", "switch", "navItem", "appTile", "webBrowser", "conversation", "approvalCard", "statCard",
    };

    private static readonly HashSet<string> ContainerNodeKinds = new(StringComparer.Ordinal)
    {
        "column", "row", "grid", "surface",
    };

    public IReadOnlyList<(string ScreenName, IScreen Screen)> ResolveScreens(IReadOnlyList<(string ScreenName, IScreen Screen)>? screens)
    {
        if (screens is { Count: > 0 } explicitScreens) { return explicitScreens; }
        var discovered = services?.GetServices<IScreen>().ToArray();
        return discovered is { Length: > 0 } ? [.. discovered.Select((s, i) => ($"di-screen-{i + 1}", s))] : [];
    }

    public async Task<(int AuditedScreens, int UiViolations, bool McpPassed, bool PlaywrightPassed, int ErrorLogs)> AuditScreensAsync(
        IReadOnlyList<(string ScreenName, IScreen Screen)> screens,
        bool touchesUi,
        List<EngineerLiveProbe> probes,
        List<string> traces)
    {
        int audited = 0, violationsTotal = 0, errorLogs = 0;
        bool mcpPassed = true, playwrightPassed = true;

        void FailScreen(string screenName, string detail, int issues = 1)
        {
            mcpPassed = false;
            if (touchesUi) { playwrightPassed = false; }
            errorLogs += issues;
            violationsTotal += issues;
            probes.Add(new EngineerLiveProbe($"mcp-screen-{screenName}", "mcp", false, 500, detail));
        }

        foreach (var (name, screen) in screens)
        {
            try
            {
                var view = await screen.Open().ConfigureAwait(false) ?? await screen.Read().ConfigureAwait(false);
                if (view is null)
                {
                    FailScreen(name, $"IScreen.Open()/Read() returned null for '{name}'.");
                    continue;
                }

                audited++;
                var enforce = touchesUi || (view.View.ValueKind == JsonValueKind.Object && view.View.TryGetProperty("root", out _));
                var audit = AuditScreenViewJson(view.View, enforce);
                var healthy = audit.NodeCount > 0 && audit.ErrorNodeCount == 0 && audit.Violations.Count == 0;
                var suffix = audit.Violations.Count > 0 ? $" Violations: {string.Join("; ", audit.Violations.Take(8))}" : string.Empty;
                var detail = string.Create(CultureInfo.InvariantCulture, $"IScreen '{name}' rendered {audit.NodeCount} node(s), {audit.KeyedCount} keyed control(s), {audit.ErrorNodeCount} error node(s).{suffix}");
                if (healthy) { probes.Add(new EngineerLiveProbe($"mcp-screen-{name}", "mcp", true, 200, detail)); }
                else { FailScreen(name, detail, Math.Max(1, audit.ErrorNodeCount + audit.Violations.Count)); }
                traces.Add(string.Create(CultureInfo.InvariantCulture, $"span mcp.screen target={name} nodes={audit.NodeCount} errorNodes={audit.ErrorNodeCount} violations={audit.Violations.Count}"));
            }
            catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException && IsUnhostedScreenException(ex))
            {
                logger.LogDebug(ex, "Skipping optional IScreen health read for '{ScreenName}' in headless test host.", name);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogSwallowed(ex, $"IScreen health probe failed for '{name}'.");
                FailScreen(name, $"IScreen '{name}' read failed: {ex.Message}");
            }
        }

        return (audited, violationsTotal, mcpPassed, playwrightPassed, errorLogs);
    }

    // The UI part of a candidate's live report: only its Playwright counts, probes and traces are set.
    public async Task<EngineerLiveReport> VerifyPlaywrightUiAsync(string uiUrl, CancellationToken ct)
    {
        var probes = new List<EngineerLiveProbe>();
        var traces = new List<string>();
        var pw = await ProbePlaywrightIfRegisteredAsync(touchesUi: true, uiUrl, probes, traces, ct).ConfigureAwait(false);
        return new EngineerLiveReport(pw.Passed, HostHealthy: true, McpProbesPassed: true, pw.Passed, pw.Count4xx, pw.Count5xx, ErrorSpanCount: 0, pw.ErrorLogs, [.. probes], [.. traces], $"Playwright={pw.Passed}");
    }

    public async Task<(bool Passed, int Count4xx, int Count5xx, int ErrorLogs)> ProbePlaywrightIfRegisteredAsync(
        bool touchesUi,
        string? targetUrl,
        List<EngineerLiveProbe> probes,
        List<string> traces,
        CancellationToken ct)
    {
        if (services?.GetService<IBrowserPageSession>() is { } pageSession)
        {
            if (!pageSession.Connected)
            {
                var probe = touchesUi
                    ? new EngineerLiveProbe("playwright-page-session", "playwright", false, 503, "IBrowserPageSession is disconnected during UI verification.")
                    : new EngineerLiveProbe("playwright-page-session", "playwright", true, 200, "Optional IBrowserPageSession idle (non-UI change).");
                probes.Add(probe);
                traces.Add($"span playwright.page_session passed={probe.Passed} status={probe.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? "n/a"}");
                return (probe.Passed, 0, touchesUi ? 1 : 0, touchesUi ? 1 : 0);
            }

            return await ObserveBrowserAsync(
                "playwright-page-session",
                "playwright.page_session",
                token => !string.IsNullOrWhiteSpace(targetUrl) ? pageSession.NavigateAsync(targetUrl, token) : pageSession.SnapshotAsync(token),
                probes,
                traces,
                ct).ConfigureAwait(false);
        }

        if (services?.GetService<IPlaywright>() is { } playwrightService)
        {
            try
            {
                if (!(await playwrightService.Read().ConfigureAwait(false)).Connected) { return (true, 0, 0, 0); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogSwallowed(ex, "Live IPlaywright DOM probe failed.");
                probes.Add(new EngineerLiveProbe("playwright-live-dom-probe", "playwright", false, 500, $"IPlaywright probe failed: {ex.Message}"));
                return (false, 0, 1, 1);
            }

            return await ObserveBrowserAsync(
                "playwright-live-dom-probe",
                "playwright.live_dom",
                token => !string.IsNullOrWhiteSpace(targetUrl) ? playwrightService.Navigate(targetUrl, token) : playwrightService.Snapshot(token),
                probes,
                traces,
                ct).ConfigureAwait(false);
        }

        return (true, 0, 0, 0);
    }

    private async Task<(bool Passed, int Count4xx, int Count5xx, int ErrorLogs)> ObserveBrowserAsync(
        string probeName,
        string spanName,
        Func<CancellationToken, Task<BrowserObservation>> observe,
        List<EngineerLiveProbe> probes,
        List<string> traces,
        CancellationToken ct)
    {
        try
        {
            var observation = await observe(ct).ConfigureAwait(false);
            var (probe, c4, c5, err) = EvaluateBrowserObservation(probeName, observation);
            probes.Add(probe);
            traces.Add($"span {spanName} passed={probe.Passed} status={probe.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? "n/a"}");
            return (probe.Passed, c4, c5, err);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogSwallowed(ex, $"Live {probeName} verification probe failed.");
            var probe = new EngineerLiveProbe(probeName, "playwright", false, 500, $"Playwright probe failed: {ex.Message}");
            probes.Add(probe);
            traces.Add($"span {spanName} passed=False status=500");
            return (false, 0, 1, 1);
        }
    }

    private static (EngineerLiveProbe Probe, int Count4xx, int Count5xx, int ErrorLogs) EvaluateBrowserObservation(string probeName, BrowserObservation obs)
    {
        if (string.IsNullOrWhiteSpace(obs.Url))
        {
            return (new EngineerLiveProbe(probeName, "playwright", false, 500, "Playwright observation returned empty URL."), 0, 1, 1);
        }

        var combined = $"{obs.Title}\n{obs.Text}";
        if (combined.Contains("500 Internal Server Error", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("HTTP ERROR 5", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Unhandled Exception", StringComparison.OrdinalIgnoreCase))
        {
            return (new EngineerLiveProbe(probeName, "playwright", false, 500, $"Playwright DOM reported 5xx/unhandled error on '{obs.Url}'."), 0, 1, 1);
        }

        if (combined.Contains("404 Not Found", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("HTTP ERROR 4", StringComparison.OrdinalIgnoreCase))
        {
            return (new EngineerLiveProbe(probeName, "playwright", false, 404, $"Playwright DOM reported 4xx error on '{obs.Url}'."), 1, 0, 1);
        }

        return (new EngineerLiveProbe(probeName, "playwright", true, 200, $"Playwright live page verified at '{obs.Url}' (title='{obs.Title}', {obs.Links.Length} link(s), 0 HTTP/DOM errors)."), 0, 0, 0);
    }

    internal static ScreenViewAudit AuditScreenViewJson(JsonElement element, bool enforceUiInvariants)
    {
        var violations = new List<string>();
        if (element.ValueKind != JsonValueKind.Object)
        {
            violations.Add("View payload is not a JSON object.");
            return new ScreenViewAudit(0, 0, 1, violations);
        }

        var rootTarget = element;
        if (element.TryGetProperty("root", out var rootProp))
        {
            if (rootProp.ValueKind != JsonValueKind.Object)
            {
                violations.Add("View.Root is null or not an object.");
                return new ScreenViewAudit(0, 0, 1, violations);
            }

            rootTarget = rootProp;
        }

        if (enforceUiInvariants && !TryGetNonBlankString(rootTarget, "kind", out _))
        {
            violations.Add("View.Root is missing a valid node 'kind'.");
        }

        int nodes = 0, keyedCount = 0, errors = 0;
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        WalkViewElement(rootTarget, enforceUiInvariants, ref nodes, ref keyedCount, ref errors, seenKeys, violations);
        return new ScreenViewAudit(nodes, keyedCount, errors, violations);
    }

    private static void WalkViewElement(JsonElement element, bool enforceUiInvariants, ref int nodes, ref int keyedCount, ref int errors, HashSet<string> seenKeys, List<string> violations)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) { WalkViewElement(item, enforceUiInvariants, ref nodes, ref keyedCount, ref errors, seenKeys, violations); }
            return;
        }

        if (element.ValueKind != JsonValueKind.Object) { return; }

        var kindStr = element.TryGetProperty("kind", out var kindEl) && kindEl.ValueKind == JsonValueKind.String ? kindEl.GetString() : null;
        if (kindStr is not null || element.TryGetProperty("type", out _) || element.TryGetProperty("$type", out _))
        {
            nodes++;
            if (IsErrorNode(element, kindStr)) { errors++; }
            if (enforceUiInvariants && kindStr is not null) { ValidateUiNodeInvariants(element, kindStr, ref keyedCount, seenKeys, violations); }
        }

        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(kindStr, "neuronRef", StringComparison.Ordinal) && string.Equals(prop.Name, "props", StringComparison.OrdinalIgnoreCase)) { continue; }
            WalkViewElement(prop.Value, enforceUiInvariants, ref nodes, ref keyedCount, ref errors, seenKeys, violations);
        }
    }

    private static bool IsErrorNode(JsonElement element, string? kindStr)
        => string.Equals(kindStr, "errorLine", StringComparison.Ordinal)
            || HasStringProperty(element, "tone", "error")
            || HasStringProperty(element, "severity", "error")
            || HasStringProperty(element, "status", "crashed")
            || (string.Equals(kindStr, "progress", StringComparison.Ordinal) && element.TryGetProperty("showError", out var showErr) && showErr.ValueKind == JsonValueKind.True);

    private static bool HasStringProperty(JsonElement obj, string name, string expected)
        => obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String && string.Equals(prop.GetString(), expected, StringComparison.OrdinalIgnoreCase);

    private static void ValidateUiNodeInvariants(JsonElement node, string kindStr, ref int keyedCount, HashSet<string> seenKeys, List<string> violations)
    {
        if (!KeyedUiNodeKinds.Contains(kindStr)) { return; }

        var isShell = string.Equals(kindStr, "appShell", StringComparison.Ordinal);
        if (!TryGetNonBlankString(node, "key", out var nodeKey))
        {
            violations.Add(isShell ? "AppShellNode has an empty 'key'." : $"UI node '{kindStr}' is missing a non-empty 'key'.");
        }
        else
        {
            keyedCount++;
            if (!seenKeys.Add(nodeKey)) { violations.Add($"Duplicate UI node key '{nodeKey}' on '{kindStr}'."); }
        }

        if (!TryGetNonBlankString(node, "automationName", out _))
        {
            violations.Add(isShell ? "AppShellNode has an empty 'automationName'." : $"UI node '{kindStr}' is missing a non-empty 'automationName'.");
        }

        if (isShell)
        {
            if (!node.TryGetProperty("body", out var bodyEl) || bodyEl.ValueKind != JsonValueKind.Object || !TryGetNonBlankString(bodyEl, "kind", out var bodyKind))
            {
                violations.Add("AppShellNode has a null or invalid 'body' layout.");
            }
            else if (ContainerNodeKinds.Contains(bodyKind) && (!bodyEl.TryGetProperty("children", out var bodyChildren) || bodyChildren.ValueKind != JsonValueKind.Array || bodyChildren.GetArrayLength() == 0))
            {
                violations.Add($"AppShellNode body '{bodyKind}' rendered 0 children (broken empty shell layout).");
            }
        }
    }

    private static bool TryGetNonBlankString(JsonElement obj, string propertyName, out string value)
    {
        if (obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String && prop.GetString() is { } raw && !string.IsNullOrWhiteSpace(raw))
        {
            value = raw;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool IsUnhostedScreenException(Exception ex)
        => ex.Message.Contains("not registered", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("No registration", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("unknown", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("app.engineer", StringComparison.OrdinalIgnoreCase);

    internal sealed record ScreenViewAudit(int NodeCount, int KeyedCount, int ErrorNodeCount, IReadOnlyList<string> Violations);
}
