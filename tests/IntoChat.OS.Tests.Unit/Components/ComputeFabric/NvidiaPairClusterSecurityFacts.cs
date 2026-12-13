using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.ComputeFabric;
using IntoChat.ComputeFabric.Domain;
using IntoChat.ComputeFabric.Domain.Backends;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Networking;
using IntoChat.OS.Host.Primitives;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Components.ComputeFabric;

/// <summary>
/// Security and adversarial verification for <see cref="NvidiaPairClusterBackend"/>, <see cref="GpuNamespaceJailManager"/>,
/// and <see cref="VerifiedModelStore"/> (#893, #895, #896, #897):
/// <list type="number">
/// <item>NVIDIA PAIR (<c>nvpair</c>) jail spec strictly disables LAN mDNS (<c>--no-mdns</c>), binds exclusively to <c>10.254.0.2:11434</c>, and routes over <c>wg-personal0</c>.</item>
/// <item><see cref="GpuNamespaceJailManager"/> emits zero default WAN route, read-only <c>/var/lib/intochat/models</c> mount, <c>nftables</c> forward drop outside <c>wg-personal0</c>, and strips secret environment variables.</item>
/// <item>Constant-time 6-digit PIN pairing enforces 5-minute TTL and burns the ticket permanently on the 3rd failed strike.</item>
/// <item><see cref="VerifiedModelStore"/> verifies SHA-256 before moving blobs from staging into read-only models directory, purging corrupt files immediately and blocking symlink/traversal escapes via <see cref="PathConfinement"/>.</item>
/// </list>
/// </summary>
public sealed class NvidiaPairClusterSecurityFacts
{
    [Fact]
    public void NvpairJailSpecDisablesMdnsBindsToJailVethAndPinsWgPersonal0Interface()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));
        var backend = CreatePairBackend(clock);

        var spec = backend.BuildNvpairJailSpec("/usr/bin/nvpair");
        Assert.Equal("nvpair", spec.WorkerName);
        Assert.Equal("/usr/bin/nvpair", spec.ExecutablePath);
        Assert.Contains("--no-mdns", spec.Arguments);
        Assert.Contains("--bind", spec.Arguments);
        Assert.Contains("10.254.0.2:11434", spec.Arguments);
        Assert.Contains("--interface", spec.Arguments);
        Assert.Contains(WireGuardPeerManager.PersonalClusterInterface, spec.Arguments);
        Assert.Equal("1", spec.EnvironmentVariables["NVPAIR_DISABLE_MDNS"]);
        Assert.Equal("10.254.0.2:11434", spec.EnvironmentVariables["NVPAIR_BIND_ADDR"]);
    }

    [Fact]
    public void GpuNamespaceJailProvisioningPlanHasZeroDefaultRouteDropsWanForwardingAndStripsSecrets()
    {
        var topology = new GpuJailTopology();
        var plan = GpuNamespaceJailManager.BuildProvisioningPlan(topology);

        // Zero default route (0.0.0.0/0 or ::/0 or "default") anywhere in the netns provisioning commands
        foreach (var (_, args) in plan)
        {
            var joined = string.Join(' ', args);
            Assert.DoesNotContain("default", joined, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("0.0.0.0/0", joined, StringComparison.Ordinal);
            Assert.DoesNotContain("::/0", joined, StringComparison.Ordinal);
        }

        // Host nftables explicitly drops forwarded packets from veth-gpu0 toward any interface other than wg-personal0
        Assert.Contains(plan, cmd =>
            cmd.Binary == "nft"
            && string.Join(' ', cmd.Args).Contains("iifname veth-gpu0 oifname != \"wg-personal0\" drop", StringComparison.Ordinal));

        var tempModelsDir = Directory.CreateTempSubdirectory("intochat-gpu-models-ro-").FullName;
        try
        {
            var customTopology = topology with { VerifiedModelsReadOnlyPath = tempModelsDir };
            var manager = new GpuNamespaceJailManager(new StubConfinedProcessRunner());
            var procSpec = new GpuJailProcessSpec(
                WorkerName: "ollama",
                ExecutablePath: "/usr/bin/ollama",
                Arguments: ["serve"],
                WorkingDirectory: tempModelsDir,
                EnvironmentVariables: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["OLLAMA_HOST"] = "10.254.0.2:11435",
                    ["OPENAI_API_KEY"] = "sk-secret-must-be-stripped",
                    ["ANTHROPIC_API_KEY"] = "sk-ant-secret-must-be-stripped",
                    ["INTOCHAT_MASTER_SECRET"] = "master-secret-must-be-stripped",
                    ["GITHUB_TOKEN"] = "ghp-secret-must-be-stripped",
                });

            var confined = manager.BuildConfinementSpec(customTopology, procSpec);
            Assert.Contains(PathConfinement.Normalize(tempModelsDir), confined.ReadOnlyPaths);
            Assert.Empty(confined.ReadWritePaths);
            Assert.Equal("10.254.0.2:11435", confined.CleanEnvironment["OLLAMA_HOST"]);
            Assert.False(confined.CleanEnvironment.ContainsKey("OPENAI_API_KEY"));
            Assert.False(confined.CleanEnvironment.ContainsKey("ANTHROPIC_API_KEY"));
            Assert.False(confined.CleanEnvironment.ContainsKey("INTOCHAT_MASTER_SECRET"));
            Assert.False(confined.CleanEnvironment.ContainsKey("GITHUB_TOKEN"));
        }
        finally
        {
            Directory.Delete(tempModelsDir, recursive: true);
        }
    }

    [Fact]
    public void SixDigitPinPairingSucceedsOnceAndBurnsTicketImmediatelyOnThirdFailedAttempt()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));
        var backend = CreatePairBackend(clock);
        var peerWgUri = new Uri("http://[fd7a:6963:1122:3344:5566:7788:99aa:bbcc]:11434");

        // 1. Valid 6-digit PIN pairs cleanly and consumes the single-use ticket
        var ticket1 = backend.BeginPinPairing("Desktop RTX 5090");
        Assert.Equal(6, ticket1.SixDigitPin.Length);
        Assert.True(ticket1.SixDigitPin.All(char.IsAsciiDigit));

        var paired = backend.VerifyAndConsumePinPairing(peerWgUri, ticket1.SixDigitPin, ["qwen3.5:32b", "deepseek-r1:70b"]);
        Assert.Equal("Desktop RTX 5090", paired.ClusterLabel);
        Assert.Equal(peerWgUri.AbsoluteUri.TrimEnd('/'), paired.WireGuardEndpoint);
        Assert.Equal(["qwen3.5:32b", "deepseek-r1:70b"], paired.AdvertisedModels);

        // Replaying the consumed PIN fails closed
        Assert.Throws<CryptographicException>(() =>
            backend.VerifyAndConsumePinPairing(peerWgUri, ticket1.SixDigitPin));

        // 2. Brute-force 3-strike ticket burn: even presenting the RIGHT PIN on attempt #4 fails!
        var ticket2 = backend.BeginPinPairing("Studio RTX 4090");
        var wrongPin = ticket2.SixDigitPin == "000000" ? "999999" : "000000";

        Assert.Throws<CryptographicException>(() => backend.VerifyAndConsumePinPairing(peerWgUri, wrongPin));
        Assert.Throws<CryptographicException>(() => backend.VerifyAndConsumePinPairing(peerWgUri, wrongPin));
        var burnEx = Assert.Throws<CryptographicException>(() => backend.VerifyAndConsumePinPairing(peerWgUri, wrongPin));
        Assert.Contains("TicketBurned", burnEx.Message, StringComparison.Ordinal);

        // 4th attempt with the actual valid PIN must fail because the ticket was permanently burned!
        Assert.Throws<CryptographicException>(() =>
            backend.VerifyAndConsumePinPairing(peerWgUri, ticket2.SixDigitPin));
    }

    [Fact]
    public void SixDigitPinPairingExpiresStrictlyAtFiveMinutes()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));
        var backend = CreatePairBackend(clock);
        var peerWgUri = new Uri("http://[fd7a:6963:aaaa:bbbb:cccc:dddd:eeee:ffff]:11434");

        var ticket = backend.BeginPinPairing("Home Server RTX");
        clock.Advance(TimeSpan.FromMinutes(5));

        var expiredEx = Assert.Throws<CryptographicException>(() =>
            backend.VerifyAndConsumePinPairing(peerWgUri, ticket.SixDigitPin));
        Assert.Contains("TicketExpired", expiredEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VerifiedModelStoreAtomicallyPromotesValidSha256DeletesTamperedBlobsAndConfinesPaths()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("intochat-verified-models-").FullName;
        var verifiedDir = Path.Combine(root, "models");
        var stagingDir = Path.Combine(root, "models-staging");
        var outsideDir = Path.Combine(root, "outside");
        Directory.CreateDirectory(verifiedDir);
        Directory.CreateDirectory(stagingDir);
        Directory.CreateDirectory(outsideDir);

        try
        {
            var store = new VerifiedModelStore(verifiedDir, stagingDir);

            // 1. Valid SHA-256 staging blob moves atomically into read-only models tree
            var validWeights = Encoding.UTF8.GetBytes("GGUF-v3-verified-sovereign-model-weights-payload");
            var validSha = Convert.ToHexStringLower(SHA256.HashData(validWeights));
            var stagingValid = Path.Combine(stagingDir, "qwen3.5-8b.gguf.part");
            await File.WriteAllBytesAsync(stagingValid, validWeights, ct);

            var committedPath = await store.CommitVerifiedModelBlobAsync(
                stagingValid,
                $"sha256:{validSha}",
                SafeRelativePath.Parse("gguf/qwen3.5-8b.gguf"),
                ct);

            Assert.False(File.Exists(stagingValid));
            Assert.True(File.Exists(committedPath));
            Assert.Equal(validWeights, await File.ReadAllBytesAsync(committedPath, ct));

            // 2. Corrupt / tampered staging blob is IMMEDIATELY deleted and never reaches verifiedDir
            var tamperedWeights = Encoding.UTF8.GetBytes("GGUF-v3-TAMPERED-BACKDOOR-WEIGHTS");
            var stagingTampered = Path.Combine(stagingDir, "tampered.gguf.part");
            await File.WriteAllBytesAsync(stagingTampered, tamperedWeights, ct);

            await Assert.ThrowsAsync<CryptographicException>(async () =>
                await store.CommitVerifiedModelBlobAsync(
                    stagingTampered,
                    validSha,
                    SafeRelativePath.Parse("gguf/tampered.gguf"),
                    ct));

            Assert.False(File.Exists(stagingTampered));
            Assert.False(File.Exists(Path.Combine(verifiedDir, "gguf", "tampered.gguf")));

            // 3. Staging path outside _stagingRoot is rejected by PathConfinement.Resolve
            var outsideFile = Path.Combine(outsideDir, "escaped.gguf");
            await File.WriteAllBytesAsync(outsideFile, validWeights, ct);
            await Assert.ThrowsAsync<ConfinementDenied>(async () =>
                await store.CommitVerifiedModelBlobAsync(
                    outsideFile,
                    validSha,
                    SafeRelativePath.Parse("gguf/escaped.gguf"),
                    ct));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static NvidiaPairClusterBackend CreatePairBackend(TimeProvider clock)
    {
        var jail = new GpuNamespaceJailManager(new StubConfinedProcessRunner());
        var probe = new NvmlAndPowerTelemetryProbe(
            gpuOverride: static () => new GpuLiveTelemetry("NVIDIA GeForce RTX 5090", 32L * 1024 * 1024 * 1024, 4L * 1024 * 1024 * 1024, 52, 85.0, IsSleepingD3Cold: false),
            powerOverride: static () => new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: 100, IsDischarging: false));
        var gate = new ThermalBatteryGate(probe);
        var scheduler = new LocalPriorityScheduler(gate);
        var egress = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
        return new NvidiaPairClusterBackend(jail, scheduler, gate, egress, clock);
    }

    private sealed class StubConfinedProcessRunner : IConfinedProcessRunner
    {
        public Task<ConfinedProcessResult> RunAsync(ConfinementSpec spec, CancellationToken cancellationToken = default)
            => Task.FromResult(new ConfinedProcessResult(0, string.Empty, string.Empty, TimedOut: false, TimeSpan.Zero, ConfinementMode.JobObject));

        public ConfinedProcessSession StartSession(ConfinementSpec spec)
            => throw new NotSupportedException();
    }
}
