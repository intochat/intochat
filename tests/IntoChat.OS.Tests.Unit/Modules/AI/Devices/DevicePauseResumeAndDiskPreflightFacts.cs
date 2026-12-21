using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Apps.Tests.Unit.Settings;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Support.Fakes.Devices;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Devices;

public sealed class DevicePauseResumeAndDiskPreflightFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const long GiB = 1024L * 1024L * 1024L;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "intochat-dev-pause-" + Guid.NewGuid().ToString("N")[..8]);

    public DevicePauseResumeAndDiskPreflightFacts() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) { Directory.Delete(_tempDir, recursive: true); } }
        catch (IOException ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    [Fact]
    public void DiskSpacePreflightCheckEnforcesOnePointOneFiveMargin()
    {
        var insufficient = DiskSpacePreflightCheck.Evaluate(_tempDir, 10_000_000_000L, static _ => 11_000_000_000L);
        var sufficient = DiskSpacePreflightCheck.Evaluate(_tempDir, 10_000_000_000L, static _ => 11_500_000_000L);

        Assert.False(insufficient.Sufficient);
        Assert.Contains("1.15x", insufficient.ErrorMessage!, StringComparison.Ordinal);
        Assert.True(sufficient.Sufficient);
        Assert.Null(sufficient.ErrorMessage);
    }

    [Fact]
    public async Task DeviceNeuronInstallRejectsInsufficientDiskSpaceWithActionableFailedState()
    {
        var runtime = new FakeLocalRuntime(RuntimeId.Ollama);
        var installer = new DeviceInstaller(edge: TestEdge.Authority);
        var machine = new MachineId(Path.Combine(_tempDir, "machine.id"));
        var hw = new StubHardwareProbe(new Hardware(32 * GiB, 16 * GiB, [Accelerator.Cuda]));

        await using var os = TestOS.Local(o => o.Services = new ServiceCollection()
            .AddSingleton(machine)
            .AddSingleton<IHardwareProbe>(hw)
            .AddSingleton<ILocalRuntime>(runtime)
            .AddSingleton(installer)
            .AddSingleton<Func<string, long>>(static _ => 500_000_000L)
            .BuildServiceProvider())
            .Register<DeviceNeuron>();

        var device = os.Get<IDevice>(new NeuronId(new BrainId("owner"), "devices.device", $"devices/{machine.Value}"));
        using var _ = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", new BrainId("owner")), Standing.Owner));
        await device.Install(KnownModels.Qwen35.Id);
        var view = await device.Read();

        var failed = Assert.Single(view.Queue, static q => q.State == InstallState.Failed);
        Assert.Equal(KnownModels.Qwen35.Id, failed.Model);
        Assert.Contains("Insufficient disk space", failed.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeviceNeuronPausePreservesPartFileAndResumeCompletesDownload()
    {
        var partFile = Path.Combine(Directory.CreateDirectory(Path.Combine(_tempDir, "qwen3.5_4b")).FullName, "weights.gguf.part");
        await File.WriteAllBytesAsync(partFile, [1, 2, 3, 4], Ct);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new PausableFakeRuntime(started);
        var installer = new DeviceInstaller(edge: TestEdge.Authority);
        await installer.StartAsync(Ct);
        try
        {
            var machine = new MachineId(Path.Combine(_tempDir, "machine-pr.id"));
            await using var os = CreateDeviceTestOs(machine, runtime, installer, static _ => 100L * GiB);
            var device = os.Get<IDevice>(new NeuronId(new BrainId("owner"), "devices.device", $"devices/{machine.Value}"));
            using var _ = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", new BrainId("owner")), Standing.Owner));
            await device.Install(KnownModels.Qwen35.Id);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);

            await device.Pause(KnownModels.Qwen35.Id);
            Assert.Equal(InstallState.Paused, Assert.Single((await WaitForQueueStateAsync(device, InstallState.Paused)).Queue).State);
            Assert.True(File.Exists(partFile));

            runtime.AllowFinish = true;
            await device.Resume(KnownModels.Qwen35.Id);
            Assert.Contains((await WaitForQueueStateAsync(device, InstallState.Ready)).Queue, static q => q.State == InstallState.Ready);
        }
        finally { await installer.StopAsync(Ct); }
    }

    [Fact]
    public void AiLocalRuntimeSubpageRendersHardwareBannerCatalogCardsAndPausedActions()
    {
        var hw = new Hardware(16 * GiB, 8 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);
        var pausedInstall = new Install(KnownModels.Qwen35.Id, RuntimeId.Ollama, InstallState.Paused, 42, 420, 1000, null, null);
        var readyModel = new DeviceModel(KnownModels.EmbeddingGemma, RuntimeId.Ollama, InstallState.Ready, Fit.Good);
        var state = new ModelsBillingSettingsState(Device: new DeviceView("m1", hw, [], [readyModel], [pausedInstall]));

        var group = AiLocalRuntimeSubpage.InstallsGroup(state);
        var json = JsonSerializer.Serialize(SettingsPageRenderer.Render(new SettingsPageModel("models", "Models", null, [group]),
            new SettingsContext(new SettingsAppState(), new(), new((_, _) => new Text("t"), (_, _) => new Text("c"), (_, _) => new Text("f"), (_, _) => new Text("b")))),
            RuntimeProtocol.OptionsFor(typeof(Node)));

        Assert.Contains("Hardware readiness", json, StringComparison.Ordinal);
        Assert.Contains("Muse Glimmer 1.5", json, StringComparison.Ordinal);
        Assert.Contains("Route to Cloud / Subscription", json, StringComparison.Ordinal);
        Assert.Contains("Resume", json, StringComparison.Ordinal);
        Assert.Contains("Bind to Embed", json, StringComparison.Ordinal);
        Assert.Contains("Custom Ollama / GGUF ID", json, StringComparison.Ordinal);
        Assert.Contains("\"field\":\"resume-model\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Install a local model", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsCommandRouterDispatchesPauseResumeCancelAndBindRoleActions()
    {
        var runtime = new PausableFakeRuntime(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var installer = new DeviceInstaller(edge: TestEdge.Authority);
        await installer.StartAsync(Ct);
        try
        {
            var machine = new MachineId(Path.Combine(_tempDir, "machine-ui.id"));
            await using var os = CreateDeviceTestOs(machine, runtime, installer, static _ => 100L * GiB).RegisterCatalog().RegisterSettingsSubScreens();
            using var _ = os.Edge.Enter(os.Edge.Person("local", "local", new BrainId("local")));
            var settings = await os.Install<SettingsApp>();
            await settings.Request("settings.inline-save", new SettingsInlineSave("bind-role:chat", "qwen3.5:4b"));
            await settings.Request("settings.inline-save", new SettingsInlineSave("install-model", "qwen3.5:4b"));
            await settings.Request("settings.inline-save", new SettingsInlineSave("pause-model", "qwen3.5:4b"));
            await settings.Request("settings.inline-save", new SettingsInlineSave("resume-model", "qwen3.5:4b"));
            await settings.Request("settings.inline-save", new SettingsInlineSave("cancel-model", "qwen3.5:4b"));
            var user = await os.Get<IUserSettings>(new NeuronId(new BrainId("local"), "os.settings", IUserSettings.DefaultKey)).Read();
            Assert.Equal("qwen3.5:4b", user.DefaultModel);
        }
        finally { await installer.StopAsync(Ct); }
    }

    private static TestOS CreateDeviceTestOs(MachineId machine, ILocalRuntime runtime, DeviceInstaller installer, Func<string, long> diskSpaceReader)
        => TestOS.Local(o => o.Services = new ServiceCollection()
            .AddSingleton(machine)
            .AddSingleton<IHardwareProbe>(new StubHardwareProbe(new Hardware(32 * GiB, 16 * GiB, [Accelerator.Cuda])))
            .AddSingleton<ILocalRuntime>(runtime)
            .AddSingleton(installer)
            .AddSingleton(diskSpaceReader)
            .BuildServiceProvider())
            .Register<DeviceNeuron>();

    private static async Task<DeviceView> WaitForQueueStateAsync(IDevice device, InstallState expected)
    {
        for (var i = 0; i < 40; i++)
        {
            var view = await device.Read();
            if (view.Queue.Any(q => q.State == expected)) { return view; }
            await Task.Delay(25, Ct);
        }
        return await device.Read();
    }

    private sealed class PausableFakeRuntime(TaskCompletionSource started) : ILocalRuntime
    {
        public RuntimeId Id => RuntimeId.Ollama;
        public bool AllowFinish { get; set; }
        public Task<RuntimeStatus> Probe(CancellationToken ct) => Task.FromResult(new RuntimeStatus(Id, true, "1.0", null));
        public async IAsyncEnumerable<ModelCard> Catalog([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) { await Task.CompletedTask; yield return KnownModels.Qwen35; }
        public async IAsyncEnumerable<ModelCard> Installed([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) { await Task.CompletedTask; yield break; }
        public Task<IReadOnlyCollection<ModelId>> Loaded(CancellationToken ct) => Task.FromResult<IReadOnlyCollection<ModelId>>([]);
        public Task Remove(ModelId id, CancellationToken ct) => Task.CompletedTask;
        public Microsoft.Extensions.AI.IChatClient Chat(ModelId id) => throw new NotSupportedException();

        public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            yield return new InstallProgress(id, InstallState.Downloading, 42, 420, 1000);
            started.TrySetResult();
            if (!AllowFinish)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            yield return new InstallProgress(id, InstallState.Ready, 100, 1000, 1000);
        }
    }

    private sealed class StubHardwareProbe(Hardware hardware) : IHardwareProbe
    {
        public Hardware Read() => hardware;
        public void ReportNpu() { }
    }
}
