using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Scenarios;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Tests.Support;

namespace IntoChat.OS.Tests.Unit.Scenarios;

// The Flutter driver reads the same scenario definitions as the kernel driver: ui/test/scenarios/scenarios.json must be what
// ShowcaseScenarios.All serialises to. With INTOCHAT_REGENERATE_SCENARIOS=1 the fact rewrites the file instead.
public sealed class ScenarioExportFacts
{
    [Fact]
    public void The_exported_scenarios_are_the_showcase_scenarios()
    {
        var target = Path.Combine(Root(), "ui", "test", "scenarios", "scenarios.json");
        var generated = ScenarioJson.Write(ShowcaseScenarios.All);
        if (Environment.GetEnvironmentVariable("INTOCHAT_REGENERATE_SCENARIOS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, generated);
            return;
        }
        Assert.True(File.Exists(target), $"{target} is missing; run this fact with INTOCHAT_REGENERATE_SCENARIOS=1.");
        Assert.True(File.ReadAllText(target).ReplaceLineEndings("\n") == generated,
            "scenarios.json differs from ShowcaseScenarios.All; run this fact with INTOCHAT_REGENERATE_SCENARIOS=1.");
    }

    public static TheoryData<string> Names => [.. ShowcaseScenarios.All.Select(scenario => scenario.Name)];

    // Code-first verification: runs every showcase scenario directly in-memory against the real C# GalleryApp and
    // UI Control Neurons via KernelDriver without reading or writing static view JSON dumps on disk.
    [Theory]
    [MemberData(nameof(Names))]
    public async Task Every_showcase_scenario_passes_in_memory_on_the_kernel(string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var scenario = ShowcaseScenarios.All.Single(item => item.Name == name);
        await using var os = TestOS.Local().RegisterCatalog();
        var driver = await KernelDriver.Start(os);
        var verdict = await ScenarioRunner.Run(scenario, driver, new InMemoryRun(), ct);
        Assert.True(verdict.Passed, $"Scenario '{name}' failed at step {verdict.FailedStep}: {verdict.Reason}");
        var snapshot = await driver.Snapshot();
        Assert.Equal(JsonValueKind.Object, snapshot.ValueKind);
    }

    [Fact]
    public void No_committed_static_view_json_dumps_exist()
    {
        var scenarioViewsDir = Path.Combine(Root(), "ui", "test", "scenarios", "views");
        Assert.False(Directory.Exists(scenarioViewsDir) && Directory.EnumerateFiles(scenarioViewsDir, "*.json", SearchOption.AllDirectories).Any(),
            $"Static scenario view JSON dumps must not be committed under {scenarioViewsDir}.");
    }

    [Fact]
    public void Every_gallery_page_has_one_scenario()
        => Assert.Equal(GalleryPages.All.Select(page => page.Id), ShowcaseScenarios.All.Select(scenario => scenario.Name));

    private sealed class InMemoryRun : IRun
    {
        private ScenarioRunState _state = new("", "", 0, null);

        public Task Start(string scenario, string driver)
        {
            _state = new(scenario, driver, 0, null);
            return Task.CompletedTask;
        }

        public Task Step(int index, ScenarioStep step, string outcome, string? shown, string? evidenceRef)
        {
            _state = _state with { Steps = _state.Steps + 1 };
            return Task.CompletedTask;
        }

        public Task Finish(RunVerdict verdict)
        {
            _state = _state with { Verdict = verdict };
            return Task.CompletedTask;
        }

        public Task<ScenarioRunState> Read() => Task.FromResult(_state);
    }

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ui", "pubspec.yaml"))) { return directory.FullName; }
        }
        throw new DirectoryNotFoundException("No repository root (ui/pubspec.yaml) above " + AppContext.BaseDirectory);
    }
}
