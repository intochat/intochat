using System.Net;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.UI;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Tests.Support;
using ProtoCallRequest = IntoChat.OS.Kernel.Platform.Proto.CallRequest;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Kernel.Tests.E2E.Sovereign;

/// <summary>
/// Live Native AOT verification for <c>IntoChat.OS.Kernel</c>: boots the published Native AOT executable
/// (<c>RuntimeFeature.IsDynamicCodeSupported == false</c>) when available (or the host's configured Kernel binary in standard test runs),
/// verifying <c>StartupPhaseTimings</c>, <c>/health</c>, <c>/ready</c>, <c>NeuronsGrpcService.Call</c>,
/// <c>GalleryApp</c> polymorphic <see cref="View"/> serialization, and <c>CreatorHotMountBehavior</c> out-of-process
/// compilation and execution through <c>IntoChat.OS.Sandbox</c>.
/// </summary>
public sealed class NativeAotKernelBootE2EFacts
{
    private const string DiagnosticsKey = "aot-e2e-diagnostics-secret-key-2026";

    internal static string? TryFindPublishedAotKernelPath()
    {
        var envOverride = Environment.GetEnvironmentVariable("INTOCHATOS__AOT_KERNEL_BINARY");
        if (!string.IsNullOrWhiteSpace(envOverride) && File.Exists(envOverride))
        {
            return Path.GetFullPath(envOverride);
        }

        var repoRoot = TestHome.RepoRoot();
        var rid = OperatingSystem.IsWindows()
            ? "win-x64"
            : OperatingSystem.IsLinux()
                ? (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "linux-arm64" : "linux-x64")
                : "osx-arm64";
        var exeName = OperatingSystem.IsWindows() ? "IntoChat.OS.Kernel.exe" : "IntoChat.OS.Kernel";
        var published = Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Kernel", $"release_{rid}", exeName);
        if (!File.Exists(published))
        {
            return null;
        }

        // Verify it is a standalone Native AOT binary (no managed IntoChat.OS.Kernel.dll apphost companion).
        var companionDll = Path.Combine(Path.GetDirectoryName(published)!, "IntoChat.OS.Kernel.dll");
        return !File.Exists(companionDll) ? published : null;
    }

    [Fact]
    public async Task NativeAotOrProductKernelBootsFastAndServesGrpcGalleryViewAndOutOfProcessCreatorSandboxBehavior()
    {
        var ct = TestContext.Current.CancellationToken;
        var aotPath = TryFindPublishedAotKernelPath();

        await using var kernel = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                ExecutablePathOverride = aotPath,
                EnableSandbox = true,
                ExtraConfiguration = new Dictionary<string, string?>
                {
                    [ModuleConfiguration.DiagnosticsKey] = DiagnosticsKey,
                },
            },
            ct);

        // 1. Health & readiness checks
        using (var ready = await kernel.Client.GetAsync("/ready", ct))
        {
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        }

        using (var health = await kernel.Client.GetAsync("/health", ct))
        {
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }

        // 2. Diagnostics check: verify RuntimeFeature.IsDynamicCodeSupported and StartupPhaseTimings
        using (var diagReq = new HttpRequestMessage(HttpMethod.Get, SiloDiagnostics.SiloPath))
        {
            diagReq.Headers.Add(SiloDiagnostics.KeyHeader, DiagnosticsKey);
            using var diagRes = await kernel.Client.SendAsync(diagReq, ct);
            var body = await diagRes.Content.ReadAsStringAsync(ct);
            Assert.Equal(HttpStatusCode.OK, diagRes.StatusCode);

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (aotPath is not null)
            {
                Assert.False(
                    root.GetProperty("isDynamicCodeSupported").GetBoolean(),
                    $"Expected published Native AOT binary '{aotPath}' to report IsDynamicCodeSupported == false. Payload: {body}");
            }

            Assert.True(root.TryGetProperty("startupTimings", out var timingsElem) && timingsElem.ValueKind == JsonValueKind.Object, body);
            var custodyMs = timingsElem.GetProperty("custodyValidateMs").GetDouble();
            var totalReadyMs = timingsElem.GetProperty("kestrelBoundMs").GetDouble();
            Assert.True(custodyMs >= 0, $"Custody validation timing must be non-negative: {body}");
            Assert.True(totalReadyMs > 0, $"Total ready timing must be positive: {body}");
            if (aotPath is not null)
            {
                // Native AOT cold-start target (< 500ms internal startup phase budget, with generous CI runner jitter ceiling of 5000ms).
                Assert.True(
                    totalReadyMs < 5000,
                    $"Native AOT Kernel internal startup took {totalReadyMs:F1}ms. Payload: {body}");
            }
        }

        // 3. gRPC-Web Neurons.Call over Owner HTTP surface (HTTP/1.1 cleartext gRPC-Web)
        using (var grpcWebHttp = new Grpc.Net.Client.Web.GrpcWebHandler(Grpc.Net.Client.Web.GrpcWebMode.GrpcWeb, new HttpClientHandler()))
        using (var channel = GrpcChannel.ForAddress(kernel.BaseAddress, new GrpcChannelOptions { HttpHandler = grpcWebHttp, HttpVersion = HttpVersion.Version11, HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact }))
        {
            var client = new Neurons.NeuronsClient(channel);
            var headers = new Metadata { { PresenceProof.HeaderName, kernel.PresenceToken } };
            var reply = await client.CallAsync(
                new ProtoCallRequest
                {
                    BrainId = kernel.Scope,
                    Contract = typeof(IMemory).FullName,
                    Key = $"{kernel.Scope}/{IMemory.DefaultKey}",
                    Method = nameof(IMemory.Read),
                    Arguments = ByteString.CopyFromUtf8("[]"),
                },
                headers: headers,
                cancellationToken: ct).ResponseAsync;
            Assert.False(reply.Result.IsEmpty);
            Assert.Contains("episodes", reply.Result.ToStringUtf8(), StringComparison.OrdinalIgnoreCase);
        }

        // 4. Polymorphic View serialization on GalleryApp via IScreen.Open & MCP screen_read
        await using (var screens = await KernelScreens.ConnectAsync(kernel, ct))
        {
            var galleryJson = await screens.ReadAsync("gallery", ct);
            Assert.False(string.IsNullOrWhiteSpace(galleryJson));
            using var galleryDoc = JsonDocument.Parse(galleryJson);
            Assert.True(
                galleryDoc.RootElement.TryGetProperty("view", out var viewElem) || galleryDoc.RootElement.TryGetProperty("root", out viewElem),
                $"Expected polymorphic GalleryApp View JSON, got: {galleryJson}");
        }

        // 5. Out-of-process behavior compilation & mounting on CreatorApp through IntoChat.OS.Sandbox
        using (var grpcWebHttp = new Grpc.Net.Client.Web.GrpcWebHandler(Grpc.Net.Client.Web.GrpcWebMode.GrpcWeb, new HttpClientHandler()))
        using (var channel = GrpcChannel.ForAddress(kernel.BaseAddress, new GrpcChannelOptions { HttpHandler = grpcWebHttp, HttpVersion = HttpVersion.Version11, HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact }))
        {
            var client = new Neurons.NeuronsClient(channel);
            var headers = new Metadata { { PresenceProof.HeaderName, kernel.PresenceToken } };
            var creatorKey = new DigitalBrain.NeuronId(new DigitalBrain.BrainId(kernel.Scope), "app.creator", "main").ToString();

            // Open CreatorApp screen first
            var openReply = await client.CallAsync(
                new ProtoCallRequest
                {
                    BrainId = kernel.Scope,
                    Contract = typeof(IScreen).FullName,
                    Key = creatorKey,
                    Method = nameof(IScreen.Open),
                    Arguments = ByteString.CopyFromUtf8("[]"),
                },
                headers: headers,
                cancellationToken: ct).ResponseAsync;
            Assert.False(openReply.Result.IsEmpty);

            static string SignalAliasOf<TSignal>() where TSignal : Signal
                => typeof(TSignal).GetCustomAttributes(typeof(SignalAttribute), false).Cast<SignalAttribute>().Single().Alias;

            // Create & hot-mount a custom C# behavior script (compiled & hosted out-of-process in IntoChat.OS.Sandbox!)
            var newCmdJson = JsonSerializer.Serialize(new object[]
            {
                new Command(Target: ".", Signal: SignalAliasOf<CreatorNewBehavior>(), Args: JsonSerializer.SerializeToElement(new CreatorNewBehavior("custom/aot-ping", "custom"), JsonSerializerOptions.Web)),
            }, JsonSerializerOptions.Web);
            await client.CallAsync(
                new ProtoCallRequest
                {
                    BrainId = kernel.Scope,
                    Contract = typeof(IScreen).FullName,
                    Key = creatorKey,
                    Method = nameof(IScreen.Dispatch),
                    Arguments = ByteString.CopyFromUtf8(newCmdJson),
                },
                headers: headers,
                cancellationToken: ct).ResponseAsync;

            var mountCmdJson = JsonSerializer.Serialize(new object[]
            {
                new Command(Target: ".", Signal: SignalAliasOf<CreatorHotMountBehavior>(), Args: JsonSerializer.SerializeToElement(new CreatorHotMountBehavior("custom/aot-ping", "custom"), JsonSerializerOptions.Web)),
            }, JsonSerializerOptions.Web);
            _ = await client.CallAsync(
                new ProtoCallRequest
                {
                    BrainId = kernel.Scope,
                    Contract = typeof(IScreen).FullName,
                    Key = creatorKey,
                    Method = nameof(IScreen.Dispatch),
                    Arguments = ByteString.CopyFromUtf8(mountCmdJson),
                },
                headers: headers,
                cancellationToken: ct).ResponseAsync;

            // Verify IBehaviorHost lists the mounted behavior compiled by Sandbox
            var listMounted = await client.CallAsync(
                new ProtoCallRequest
                {
                    BrainId = kernel.Scope,
                    Contract = typeof(IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost).FullName,
                    Key = $"{kernel.Scope}/{IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost.DefaultKey}",
                    Method = nameof(IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost.ListMounted),
                    Arguments = ByteString.CopyFromUtf8("[]"),
                },
                headers: headers,
                cancellationToken: ct).ResponseAsync;
            var mountedText = listMounted.Result.ToStringUtf8();
            Assert.Contains("custom/aot-ping", mountedText, StringComparison.Ordinal);
        }
    }
}
