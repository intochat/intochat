using IntoChat.Capabilities.Secrets;
using IntoChat.Testing;
using IntoChat.Apps.Settings;
using IntoChat.Apps.Settings.Fields;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.Apps;
using IntoChat.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Apps.Tests.Unit.Settings;

public sealed class SettingsMemoryCrudFacts
{
    private static readonly BrainId Brain = new("local");

    private static async Task<InstalledApp<SettingsApp>> OpenMemorySettingsAsync(TestHost os)
    {
        os.RegisterSettingsSubScreens()
          .Register(typeof(IntoChat.Modules.AI.InoSoftware).Assembly)
          .Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("apps", "memory"));
        await os.Idle();
        return settings;
    }

    private static async Task<BrainMemoryHit[]> ReadMemoryHitsAsync(TestHost os)
    {
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        return await os.ForBrain(Brain).Get<IBrainMemory>(IBrainMemory.DefaultKey).SearchMemory(string.Empty, limit: 24);
    }

    [Fact]
    public async Task MemorySettings_supports_rule_and_fact_crud_search_scope_filter_undo_export_and_forget_guard()
    {
        using var graphs = new RelateGraphs(roots: null);
        var memoryStore = new IntoChat.Persistence.Memory.InMemoryMemoryStore();
        await using var sp = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<IntoChat.Memory.IMemoryStore>(memoryStore)
            .AddSingleton<IRelateGraphs>(graphs)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestHost.Local(o =>
        {
            o.DefaultBrain = Brain;
            o.Services = sp;
        }).RegisterCatalog();
        var settings = await OpenMemorySettingsAsync(os);

        // 1. Add OwnerRule and Fact via form submission
        await settings.SendChildCommandAsync(
            "apps",
            new SettingsSubmitForm(
                SettingsControls.MemoryAddRuleForm,
                new Dictionary<string, string>
                {
                    ["subject"] = "Testing convention",
                    ["ruleText"] = "Run unit and BDD suites before merging.",
                    ["scope"] = "repo:intochat",
                    ["importance"] = "9",
                },
                new Dictionary<string, string>()),
            Brain);

        await settings.SendChildCommandAsync(
            "apps",
            new SettingsSubmitForm(
                SettingsControls.MemoryAddFactForm,
                new Dictionary<string, string>
                {
                    ["subject"] = "Runtime stack",
                    ["text"] = "Uses .NET 11 and Orleans.",
                    ["importance"] = "7",
                },
                new Dictionary<string, string>()),
            Brain);

        var afterCreate = await ReadMemoryHitsAsync(os);
        var ruleItem = Assert.Single(afterCreate, h => h.Title == "Testing convention");
        var factItem = Assert.Single(afterCreate, h => h.Title == "Runtime stack");
        Assert.Equal("Uses .NET 11 and Orleans.", factItem.Snippet);
        var storedRule = await memoryStore.GetAsync(Brain.Value, ruleItem.Id, ["repo:intochat"], TestContext.Current.CancellationToken);
        Assert.Equal("repo:intochat", storedRule?.ScopeId);

        // 2. Edit OwnerRule inline
        await settings.SendChildCommandAsync("apps", new SettingsMemoryBeginEdit(ruleItem.Id), Brain);
        await settings.SendChildCommandAsync(
            "apps",
            new SettingsSubmitForm(
                SettingsControls.MemoryEditItemForm,
                new Dictionary<string, string>
                {
                    ["subject"] = "Testing convention",
                    ["text"] = "Run full Release gate before merging.",
                    ["scope"] = "repo:intochat",
                    ["importance"] = "10",
                },
                new Dictionary<string, string>()),
            Brain);

        var afterEdit = await ReadMemoryHitsAsync(os);
        var updatedRule = Assert.Single(afterEdit, h => h.Title == "Testing convention");
        Assert.Equal("Run full Release gate before merging.", updatedRule.Snippet);
        var storedUpdatedRule = await memoryStore.GetAsync(Brain.Value, updatedRule.Id, ["repo:intochat"], TestContext.Current.CancellationToken);
        Assert.Equal(10, storedUpdatedRule?.Importance);

        // 3. Scope filter & search filter reflected in rendered view
        await settings.SendChildCommandAsync("apps", new SettingsMemorySetScope("owner-rules"), Brain);
        var scopedRulesJson = await settings.ReadChildJsonAsync("apps", Brain);
        Assert.Contains("Run full Release gate before merging.", scopedRulesJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Uses .NET 11 and Orleans.", scopedRulesJson, StringComparison.Ordinal);

        await settings.SendChildCommandAsync("apps", new SettingsMemorySetScope("facts"), Brain);
        var scopedFactsJson = await settings.ReadChildJsonAsync("apps", Brain);
        Assert.Contains("Uses .NET 11 and Orleans.", scopedFactsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Run full Release gate before merging.", scopedFactsJson, StringComparison.Ordinal);

        await settings.SendChildCommandAsync("apps", new SettingsMemorySetScope("all"), Brain);
        await settings.SendChildCommandAsync("apps", new SettingsMemorySearch("Orleans"), Brain);
        var searchedJson = await settings.ReadChildJsonAsync("apps", Brain);
        Assert.Contains("Runtime stack", searchedJson, StringComparison.Ordinal);

        await settings.SendChildCommandAsync("apps", new SettingsMemorySearch(""), Brain);

        // 4. Delete + 1-click undo
        await settings.SendChildCommandAsync("apps", new SettingsMemoryDelete(factItem.Id), Brain);
        Assert.DoesNotContain(await ReadMemoryHitsAsync(os), f => f.Title == "Runtime stack");
        Assert.Contains("memory:undo-delete", await settings.ReadChildJsonAsync("apps", Brain), StringComparison.Ordinal);

        await settings.SendChildCommandAsync("apps", new SettingsMemoryUndoDelete(), Brain);
        Assert.Contains(await ReadMemoryHitsAsync(os), f => f.Title == "Runtime stack");

        // 5. JSON export
        await settings.SendChildCommandAsync("apps", new SettingsMemoryExport(), Brain);
        var exportedViewJson = await settings.ReadChildJsonAsync("apps", Brain);
        Assert.Contains("Exported", exportedViewJson, StringComparison.Ordinal);
        Assert.Contains("Run full Release gate before merging.", exportedViewJson, StringComparison.Ordinal);

        // 6. Bulk-clear "forget" guard refuses wrong confirmation and clears when "forget" is provided
        await settings.SendChildCommandAsync("apps", new SettingsMemoryBulkClear("nope"), Brain);
        Assert.NotEmpty(await ReadMemoryHitsAsync(os));

        await settings.SendChildCommandAsync("apps", new SettingsMemoryBulkClear("forget"), Brain);
        Assert.Empty(await ReadMemoryHitsAsync(os));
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
