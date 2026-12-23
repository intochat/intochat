using System.Reflection;
using System.Text.Json;
using IntoChat.Apps.Settings;
using IntoChat.Apps.Settings.Sections;
using IntoChat.Invocation;
using IntoChat.Tests.Support;
using IntoChat.UI;

namespace IntoChat.Tests.Unit.UI;

public sealed class SettingsFilesReactorFacts
{
    [Fact]
    public void SettingsAppHasZeroMutableInstanceFieldsAndRendersAllSections()
    {
        var instanceFields = typeof(SettingsApp)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(f => !f.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
            .ToArray();
        Assert.Empty(instanceFields);
        Assert.Null(typeof(SettingsAppState).GetProperty("OverrideBody"));

        var models = new ModelsBillingSettingsState();
        Assert.True(models.ApplyBudgetCap(0L).IsAccepted);
        var rejected = models.ApplyBudgetCap(500_000L);
        Assert.True(rejected.IsRefused);
        Assert.Contains("valid_monthly_budget", rejected.Rejection.Rules, StringComparer.Ordinal);

        foreach (var entry in SettingsApp.SearchIndex)
        {
            var state = new SettingsAppState().Navigate(entry.SectionId);
            var node = ScreenPreview.Render<SettingsApp, SettingsAppState>(state);
            var wire = JsonSerializer.Serialize(node, RuntimeProtocol.OptionsFor(typeof(Node)));
            Assert.Contains(entry.Title.Replace("&", "\\u0026", StringComparison.Ordinal), wire, StringComparison.Ordinal);
            Assert.DoesNotContain("\"mono\":true", wire, StringComparison.OrdinalIgnoreCase);
        }
    }
}
