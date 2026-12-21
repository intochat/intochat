using DigitalBrain;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.SoftwareEngineering;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Decisions;

public sealed partial class EntityPerceptionAndContractFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EntityPerception_InspectsPngBackdropsAndCodeTasksInUnderOneMillisecond_ZeroTokens()
    {
        var service = new EntityPerceptionService();
        var tempDir = Path.Combine(Path.GetTempPath(), $"perception-m8-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var (whitePath, complexPath, greenPath, navyPath) = await SeedPerceptionFixtureFilesAsync(tempDir);
            await WarmUpPerceptionAsync(service, whitePath, complexPath, tempDir);
            await AssertSpectralAndCodeVectorsAsync(service, whitePath, complexPath, greenPath, navyPath, tempDir);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task EntityContracts_DiscoverAndResolveAcrossInterchangeableAdapters_AndRouteViaTestOs()
    {
        AssertDiscoveredEntityContracts();
        AssertAdapterResolution();

        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = CreateEntityRoutingOs(services);
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        await AssertRoutedEntityGrainsAsync(os);
    }

    [Fact]
    public async Task SourceControlEntityRouter_FallsBackToLocalGit_WhenOrchestratorIpcThrows()
    {
        var services = new ServiceCollection()
            .AddSingleton<ICompartmentSlotPool>(new ThrowingOrchestratorSlotPool())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = DigitalBrain.Testing.TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<SourceControlEntityRouterNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var vcs = os.Brain.Get<ISourceControlEntity>();

        var diff = await vcs.ReadDiffAsync(Directory.GetCurrentDirectory(), Ct);
        var changed = await vcs.ListChangedFilesAsync(Directory.GetCurrentDirectory(), Ct);
        Assert.NotNull(diff);
        Assert.NotNull(changed);
    }

    [Fact]
    public async Task ProceduralScriptsAndPreflightGate_CompileCleanly_AndDetectSdksWithoutLlm()
    {
        var removeBgBundle = ShippedSkillCatalog.FindById("intochat/remove-background");
        Assert.NotNull(removeBgBundle);
        var removeBgSource = removeBgBundle!.Scripts[0].Source;
        Assert.False(string.IsNullOrWhiteSpace(removeBgSource));
        Assert.DoesNotContain("ILLM", removeBgSource, StringComparison.Ordinal);
        Assert.Contains("IEntityPerception", removeBgSource, StringComparison.Ordinal);
        Assert.Contains("IDecisionGate", removeBgSource, StringComparison.Ordinal);

        var removeBgCompiled = AppPackageCompiler.Shared.CompileBehaviorScript("remove-background", removeBgSource!);
        Assert.True(removeBgCompiled.Succeeded, string.Join("; ", removeBgCompiled.Errors));

        AssertArchitectBundleCompiles();

        var codingQuery = "Migrate Orleans grain with Aspire hosting and PublishAot across multiple modules";
        Assert.True(GiPreflightService.HasEngineeringIntent(codingQuery));
        var perception = await new EntityPerceptionService().InspectCodeTaskAsync(string.Empty, codingQuery, Ct);
        Assert.NotNull(perception.DetectedSdks);
        Assert.NotEmpty(perception.DetectedSdks!);
        Assert.True(perception.EstimatedFileFanOut > 0);
    }

    [Fact]
    public void GiPreflightService_RoutesVibeOsCalculatorAwayFromEngineeringIntent()
    {
        Assert.False(GiPreflightService.HasEngineeringIntent("build a Vibe Calculator and open it"));
        Assert.True(GiPreflightService.HasVibeOsScreenIntent("build a Vibe Calculator and open it"));
        Assert.False(GiPreflightService.HasEngineeringIntent("make a timer widget"));
        Assert.True(GiPreflightService.HasEngineeringIntent("build a C# Orleans grain in src/App.cs"));
    }
}
