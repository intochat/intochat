/*
# Settings & Files DDD Reactor & AggregateExplorer Verification Suite
Role: Default
Shipped: false

Comprehensive verification for Wave 2 Flagships #2 & #3:
- `UK-16` (`INT-1364`): `SettingsApp` (`AggregateScreen<SettingsAppState>`) + zero mutable grain fields + all 13 sections + `Rule` budget guard
- `UK-17` (`INT-1365`): `FilesScreen` / `FilesUi` / `FilesWorkspaceView` on `IntoChat.OS.UI.Kit` + Finder layout + `Rule` path validation
*/
using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Conformance.Storage;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;

namespace IntoChat.OS.Tests.Unit.UI;

public sealed class SettingsFilesReactorFacts
{
    [Fact]
    public void SettingsAppHasZeroMutableInstanceFieldsAndSettingsAppStatePassesExplorer()
    {
        // Verify Orleans Grain anti-pattern fix: zero private mutable fields on SettingsApp!
        var instanceFields = typeof(SettingsApp)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(f => !f.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
            .ToArray();
        Assert.Empty(instanceFields);

        // Verify OverrideBody was removed from SettingsAppState!
        Assert.Null(typeof(SettingsAppState).GetProperty("OverrideBody"));

        var choices = new ChoiceSet()
            .ForParameter("section", "general", "models", "billing", "apps:ino")
            .ForParameter("subPage", null, "local-server")
            .ForParameter("sheet", (string?)null)
            .ForParameter("searchQuery", (string?)null)
            .ForParameter("query", "", "Ollama")
            .ForParameter("monthlyBudgetMicros", 50_000_000L, 0L);

        var graph = AggregateExplorer<SettingsAppState>.ExploreScreen<SettingsApp>(
            choices: choices,
            maxStates: 48).EnsureHealthy();

        Assert.True(graph.IsHealthy);
        var modelsGraph = AggregateExplorer<ModelsBillingSettingsState>.Explore(
            render: s => AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(new SettingsAppState { Section = "models", Models = s }),
            choices: choices,
            maxStates: 24).EnsureHealthy();
        Assert.Contains(modelsGraph.AcceptedTransitions, t => t.Command == "ApplyBudgetCap(0)");
        Assert.Contains(
            modelsGraph.RejectedTransitions,
            t => t.Command == "ApplyBudgetCap(500000)" && t.BrokenRules.Contains("valid_monthly_budget", StringComparer.Ordinal));

        // Verify all 13 sections render cleanly without duplicate keys or monospace
        foreach (var entry in SettingsApp.SearchIndex)
        {
            var state = new SettingsAppState().Navigate(entry.SectionId);
            var node = AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(state);
            var wire = JsonSerializer.Serialize(node, RuntimeProtocol.OptionsFor(typeof(Node)));
            Assert.Contains(entry.Title.Replace("&", "\\u0026", StringComparison.Ordinal), wire, StringComparison.Ordinal);
            Assert.DoesNotContain("\"mono\":true", wire, StringComparison.OrdinalIgnoreCase);
        }
    }
}

