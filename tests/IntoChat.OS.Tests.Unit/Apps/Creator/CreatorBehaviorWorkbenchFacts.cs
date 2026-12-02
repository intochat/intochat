using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Apps.Tests.Unit.Creator;

public sealed class CreatorBehaviorWorkbenchFacts
{
    private static readonly BrainId Brain = new("local");

    private static TestOS CreateOs()
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        AppsModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance);
        var provider = services.BuildServiceProvider();

        return TestOS.Local(o =>
        {
            o.DefaultBrain = Brain;
            o.Services = provider;
        })
        .RegisterCatalog()
        .Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
    }

    private static async Task DispatchAsync<TSignal>(InstalledApp<CreatorApp> creator, TSignal signal) where TSignal : Signal
    {
        var alias = typeof(TSignal).GetCustomAttributes(typeof(SignalAttribute), false).Cast<SignalAttribute>().Single().Alias;
        await creator.Screen.Dispatch(new Command(".", alias, JsonSerializer.SerializeToElement(signal, JsonSerializerOptions.Web)));
        await creator.OS.Idle();
    }

    [Fact]
    public async Task CreatorRunScenarios_executes_feature_scenarios_deterministically_under_50ms()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        // Warm JIT/TestOS once before measuring deterministic execution latency.
        await DispatchAsync(creator, new CreatorRunScenarios(CreatorBehaviorCatalog.DefaultRouterId));
        await DispatchAsync(creator, new CreatorRunScenarios(CreatorBehaviorCatalog.DefaultRouterId));

        var report = creator.App.State.LastScenarioRun;
        Assert.NotNull(report);
        Assert.True(report.Passed, report.Summary);
        Assert.Equal(3, report.TotalCount);
        Assert.Equal(3, report.PassedCount);
        Assert.True(report.ElapsedMs < 50.0, $"Expected deterministic scenario run < 50ms, actual {report.ElapsedMs:0.0}ms.");
        Assert.All(report.Scenarios, sc => Assert.NotEmpty(sc.CausalTrace));
    }

    [Fact]
    public async Task CreatorHotMountBehavior_mounts_and_unmounts_on_IBehaviorHost()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        await DispatchAsync(creator, new CreatorNewBehavior("custom/ping-reply", "custom"));
        await DispatchAsync(creator, new CreatorHotMountBehavior("custom/ping-reply", "custom"));

        var mountedEntry = Assert.Single(creator.App.State.Behaviors, b => b.ScriptId == "custom/ping-reply");
        Assert.True(mountedEntry.IsMounted, creator.App.State.Status);
        Assert.NotNull(mountedEntry.MountedSha256);

        var host = os.ForBrain(Brain).Get<IBehaviorHost>();
        var liveList = await host.ListMounted(TestContext.Current.CancellationToken);
        Assert.Contains(liveList, m => m.ScriptId == "custom/ping-reply" && m.Sha256 == mountedEntry.MountedSha256);

        await DispatchAsync(creator, new CreatorUnmountBehavior("custom/ping-reply"));

        var unmountedEntry = Assert.Single(creator.App.State.Behaviors, b => b.ScriptId == "custom/ping-reply");
        Assert.False(unmountedEntry.IsMounted);
        Assert.DoesNotContain(await host.ListMounted(TestContext.Current.CancellationToken), m => m.ScriptId == "custom/ping-reply");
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
