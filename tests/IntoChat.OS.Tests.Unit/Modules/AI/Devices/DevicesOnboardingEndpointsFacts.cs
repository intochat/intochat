using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Onboarding;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Support.Fakes.Devices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Devices;

public sealed class DevicesOnboardingEndpointsFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const long GiB = 1024L * 1024L * 1024L;
    private readonly string _tempHome = Path.Combine(Path.GetTempPath(), "intochat-onboard-ep-" + Guid.NewGuid().ToString("N")[..8]);

    public DevicesOnboardingEndpointsFacts() => Directory.CreateDirectory(_tempHome);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempHome)) { Directory.Delete(_tempHome, recursive: true); } }
        catch (IOException ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    [Fact]
    public async Task GetOnboardingProbeAndPostPauseResumeRoutesDispatchCleanly()
    {
        var probe = CreateTestProbe();
        var stubDevice = new RecordingDevice();
        var port = ReserveFreePort();
        await using var app = await BuildTestAppAsync(port, probe, stubDevice);
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            var payload = await client.GetFromJsonAsync("/brains/owner/devices/onboarding/probe", DevicesHttpJson.Default.OnboardingProbeResponse, Ct);
            Assert.NotNull(payload);
            Assert.True(payload!.HasLocalOllama);
            Assert.True(Assert.Single(payload.Subscriptions, static s => s.ProviderId == "claude-cli").Detected);
            Assert.Equal("Local Heavy", payload.Hardware.ReadinessTier);

            var pauseResp = await client.PostAsJsonAsync("/brains/owner/devices/m1/pause", new DeviceInstallRequest("qwen3.5:4b"), DevicesHttpJson.Default.DeviceInstallRequest, Ct);
            var resumeResp = await client.PostAsJsonAsync("/brains/owner/devices/m1/resume", new DeviceInstallRequest("qwen3.5:4b"), DevicesHttpJson.Default.DeviceInstallRequest, Ct);
            Assert.Equal(HttpStatusCode.Accepted, pauseResp.StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, resumeResp.StatusCode);
            Assert.Equal(["pause:qwen3.5:4b", "resume:qwen3.5:4b"], stubDevice.Calls);
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }

    private SubscriptionOnboardingProbe CreateTestProbe()
    {
        Directory.CreateDirectory(Path.Combine(_tempHome, ".claude"));
        return new SubscriptionOnboardingProbe(
            new StubHardwareProbe(new Hardware(64 * GiB, 32 * GiB, [Accelerator.Cuda])),
            credentials: null,
            localRuntimes: [new FakeLocalRuntime(RuntimeId.Ollama)],
            userHomeDirectory: _tempHome,
            executableDetector: static cmd => cmd == "claude");
    }

    private static int ReserveFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<WebApplication> BuildTestAppAsync(int port, SubscriptionOnboardingProbe probe, IDevice device)
    {
        var ownerCaller = DigitalBrain.Testing.TestCallers.Stand(TestEdge.Authority.Person("owner", "owner", new BrainId("owner")), Standing.Owner);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Services.AddSingleton(probe);
        builder.Services.AddSingleton(TestEdge.Authority);
        builder.Services.AddSingleton<IDevice>(device);
        builder.Services.AddSingleton<INeuronProxies>(new StubProxies(device));
        builder.Services.AddSingleton<ICallerAmbient>(new StubCallerAmbient(ownerCaller));
        builder.Services.AddSingleton<IBrainAccess>(new StubBrainAccess());
        var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            ctx.Items[typeof(Caller)] = ownerCaller;
            using var _ = TestEdge.Authority.Enter(ownerCaller);
            await next();
        });
        DevicesEndpoints.Map(app);
        await app.StartAsync(Ct);
        return app;
    }

    private sealed class StubCallerAmbient(Caller caller) : ICallerAmbient
    {
        public Caller? Current => caller;
    }

    private sealed class StubBrainAccess : IBrainAccess
    {
        public ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<Member?>(new Member
            {
                PrincipalId = principalId,
                AccountId = accountId,
                BrainId = brainId,
                Role = MemberRole.Owner,
                DisplayName = "Owner",
            });
    }

    private sealed class StubProxies(IDevice device) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => (T)device;
    }

    private sealed class RecordingDevice : IDevice
    {
        public List<string> Calls { get; } = [];
        public Task<DeviceView> Read() => throw new NotSupportedException();
        public Task Use(ModelRole role, ModelId model) => Task.CompletedTask;
        public Task Install(ModelId model) => Task.CompletedTask;
        public Task Pause(ModelId model) { Calls.Add($"pause:{model.Value}"); return Task.CompletedTask; }
        public Task Resume(ModelId model) { Calls.Add($"resume:{model.Value}"); return Task.CompletedTask; }
        public Task Cancel(ModelId model) => Task.CompletedTask;
        public Task Remove(ModelId model) => Task.CompletedTask;
    }

    private sealed class StubHardwareProbe(Hardware hardware) : IHardwareProbe
    {
        public Hardware Read() => hardware;
        public void ReportNpu() { }
    }
}
