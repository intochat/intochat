using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Testing;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

public sealed class SettingsMemoryCrudFacts
{
    private static readonly BrainId Brain = new("local");

    private static async Task<InstalledApp<SettingsApp>> OpenMemorySettingsAsync(TestOS os)
    {
        os.RegisterSettingsSubScreens()
          .Register(typeof(MemoryNeuron).Assembly)
          .Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("apps", "memory"));
        await os.Idle();
        return settings;
    }

    private static async Task<MemorySnapshot> ReadMemorySnapshotAsync(TestOS os)
    {
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        return await os.ForBrain(Brain).Get<IMemory>(IMemory.DefaultKey).Read();
    }

    [Fact]
    public async Task MemorySettings_supports_rule_and_fact_crud_search_scope_filter_undo_export_and_forget_guard()
    {
        using var graphs = new RelateGraphs(roots: null);
        await using var sp = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<IRelateGraphs>(graphs)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = Brain;
            o.Services = sp;
        }).RegisterCatalog();
        var settings = await OpenMemorySettingsAsync(os);

        // 1. Add OwnerRule and Fact via form submission
        await settings.SendChildCommandAsync(
            "apps/" + SettingsControls.MemoryAddRuleForm,
            new Submit(new Dictionary<string, string>
            {
                ["subject"] = "Testing convention",
                ["ruleText"] = "Run unit and BDD suites before merging.",
                ["scope"] = "repo:intochat",
                ["importance"] = "9",
            }),
            Brain);

        await settings.SendChildCommandAsync(
            "apps/" + SettingsControls.MemoryAddFactForm,
            new Submit(new Dictionary<string, string>
            {
                ["subject"] = "Runtime stack",
                ["text"] = "Uses .NET 11 and Orleans.",
                ["importance"] = "7",
            }),
            Brain);

        var afterCreate = await ReadMemorySnapshotAsync(os);
        var ruleItem = Assert.Single(afterCreate.Notes, n => n.Subject == "Testing convention");
        var factItem = Assert.Single(afterCreate.Facts, f => f.Subject == "Runtime stack");
        Assert.Equal("repo:intochat", ruleItem.Scope);
        Assert.Equal("Uses .NET 11 and Orleans.", factItem.Text);

        // 2. Edit OwnerRule inline
        await settings.SendChildCommandAsync("apps", new SettingsMemoryBeginEdit(ruleItem.Id), Brain);
        await settings.SendChildCommandAsync(
            "apps/" + SettingsControls.MemoryEditItemForm,
            new Submit(new Dictionary<string, string>
            {
                ["subject"] = "Testing convention",
                ["text"] = "Run full Release gate before merging.",
                ["scope"] = "repo:intochat",
                ["importance"] = "10",
            }),
            Brain);

        var afterEdit = await ReadMemorySnapshotAsync(os);
        var updatedRule = Assert.Single(afterEdit.Notes, n => n.Subject == "Testing convention");
        Assert.Equal("Run full Release gate before merging.", updatedRule.Body);
        Assert.Equal(10, updatedRule.Importance);

        // 3. Scope filter & search filter reflected in rendered view
        await settings.SendChildCommandAsync("apps", new SettingsMemorySetScope("repo:intochat"), Brain);
        var scopedJson = await settings.ReadChildJsonAsync("apps", Brain);
        Assert.Contains("Testing convention", scopedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Runtime stack", scopedJson, StringComparison.Ordinal);

        await settings.SendChildCommandAsync("apps", new SettingsMemorySetScope("all"), Brain);
        await settings.SendChildCommandAsync("apps", new SettingsMemorySearch("Orleans"), Brain);
        var searchedJson = await settings.ReadChildJsonAsync("apps", Brain);
        Assert.Contains("Runtime stack", searchedJson, StringComparison.Ordinal);

        await settings.SendChildCommandAsync("apps", new SettingsMemorySearch(""), Brain);

        // 4. Delete + 1-click undo
        await settings.SendChildCommandAsync("apps", new SettingsMemoryDelete(factItem.Id), Brain);
        Assert.DoesNotContain((await ReadMemorySnapshotAsync(os)).Facts, f => f.Subject == "Runtime stack");
        Assert.Contains("memory:undo-delete", await settings.ReadChildJsonAsync("apps", Brain), StringComparison.Ordinal);

        await settings.SendChildCommandAsync("apps", new SettingsMemoryUndoDelete(), Brain);
        Assert.Contains((await ReadMemorySnapshotAsync(os)).Facts, f => f.Subject == "Runtime stack");

        // 5. JSON export
        await settings.SendChildCommandAsync("apps", new SettingsMemoryExport(), Brain);
        var exportedViewJson = await settings.ReadChildJsonAsync("apps", Brain);
        Assert.Contains("Exported memory JSON", exportedViewJson, StringComparison.Ordinal);
        Assert.Contains("Run full Release gate before merging.", exportedViewJson, StringComparison.Ordinal);

        // 6. Bulk-clear "forget" guard refuses wrong confirmation and clears when "forget" is provided
        await settings.SendChildCommandAsync("apps", new SettingsMemoryBulkClear("nope"), Brain);
        var refusedSnapshot = await ReadMemorySnapshotAsync(os);
        Assert.NotEmpty(refusedSnapshot.Notes);
        Assert.NotEmpty(refusedSnapshot.Facts);

        await settings.SendChildCommandAsync("apps", new SettingsMemoryBulkClear("forget"), Brain);
        var clearedSnapshot = await ReadMemorySnapshotAsync(os);
        Assert.Empty(clearedSnapshot.Notes);
        Assert.Empty(clearedSnapshot.Facts);
    }

    private sealed class NoopSecretRedactor : ISecretRedactor
    {
        public static NoopSecretRedactor Instance { get; } = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken)
            => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken)
            => ValueTask.FromResult(0);
    }
}
