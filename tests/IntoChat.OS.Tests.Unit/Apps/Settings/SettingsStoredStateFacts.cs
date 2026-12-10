using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

/// <summary>An older app.settings record still carrying per-slice navigation copies loads into the one top-level route.</summary>
public sealed class SettingsStoredStateFacts
{
    private static readonly BrainId Brain = new("local");

    [Fact]
    public async Task StoredSliceNavigationCopiesLoadTheTopLevelRouteAndAreNotWrittenBack()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        os.SeedStoredState(new NeuronId(Brain, "app.settings", "default"), """
            {"title":"Settings","status":"Settings","section":"models","subPage":"web-tools",
             "models":{"section":"billing","subPage":"x","computeBudgetUsd":"$99.99","monthlyBudgetMicros":99000000}}
            """);

        var settings = await os.Install<SettingsApp>();
        await settings.Request("read", new SettingsRead());

        // The route is the top-level one; the slice copies on disk never win.
        Assert.Equal("models", settings.App.State.Section);
        Assert.Equal("web-tools", settings.App.State.SubPage);

        // The page the route names renders.
        var json = await settings.ReadChildJsonAsync("models", Brain);
        Assert.Contains("Web search provider", json, StringComparison.Ordinal);

        // The budget is the stored micros, formatted on read: the old stored string is not state.
        Assert.Equal(99_000_000L, settings.App.State.Models.MonthlyBudgetMicros);
        Assert.Equal("$99.00", settings.App.State.Models.ComputeBudgetUsd);

        var resaved = JsonSerializer.Serialize(settings.App.State, RuntimeProtocol.OptionsFor(typeof(SettingsAppState)));
        using var document = JsonDocument.Parse(resaved);
        Assert.Equal("models", document.RootElement.GetProperty("section").GetString());
        Assert.Equal("web-tools", document.RootElement.GetProperty("subPage").GetString());

        var models = document.RootElement.GetProperty("models");
        Assert.False(models.TryGetProperty("section", out _));
        Assert.False(models.TryGetProperty("subPage", out _));
        Assert.False(models.TryGetProperty("computeBudgetUsd", out _));
    }
}
