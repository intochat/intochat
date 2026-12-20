using System.Net;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Release.Distribution;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Tests.Unit.Components.SystemLifecycle;

public sealed class BareMetalRing0AndOtaCompletionFacts
{
    private static string RepoRoot => DistributionOptions.FindRepoRoot();

    [Fact]
    public async Task HttpSovereignUpdatePayloadSource_DownloadsManifestUkiAndExtractsVerifiedErofsFromPackagedImgZst()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-sov-ota-{Guid.NewGuid():N}");
        try
        {
            var releaseOut = Path.Combine(tempDir, "cdn");
            var packaged = SovereignOsImagePackager.PackageDeterministicOsRelease(
                RepoRoot,
                releaseOut,
                architecture: "x86_64",
                version: "2.1.0",
                securityEpoch: 5);

            var home = SovereignHome.Resolve(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Home"] = Path.Combine(tempDir, "home") })
                .Build());

            var handler = new LocalDirectoryHttpHandler(releaseOut);
            var egress = new StubPublicEgress(handler);
            var verifier = new Ed25519ReleaseVerifier([SovereignOsImagePackager.DefaultPinnedReleasePublicKey]);
            var downloader = new SystemUpdateDownloader(egress);
            var options = new SystemLifecycleOptions
            {
                ReleaseManifestUrl = "https://releases.intochat.io/sovereign/",
                GitHubFallbackFeedUrl = string.Empty,
            };

            var source = new HttpSovereignUpdatePayloadSource(downloader, verifier, home, options, architectureOverride: "x86_64");
            var (manifest, openStream, ukiBytes) = await source.FetchLatestAsync([], ct);

            Assert.NotNull(manifest);
            Assert.NotNull(openStream);
            Assert.NotNull(ukiBytes);
            Assert.Equal("2.1.0", manifest.Version);
            Assert.Equal(5, manifest.SecurityEpoch);
            Assert.Equal(packaged.Manifest.DmVerityRootHash, manifest.DmVerityRootHash);

            await using var erofsStream = await openStream(ct);
            using var ms = new MemoryStream();
            await erofsStream.CopyToAsync(ms, ct);
            var extractedErofs = ms.ToArray();

            Assert.Equal(packaged.Manifest.DmVerityRootHash, InactiveSlotBlockWriter.ComputeDeterministicDmVerityRootHash(extractedErofs));
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task LinuxBareMetalBlockTarget_ExecutesRepartDmVerityCloneDualKeyslotLuks2Tpm2AndBootctlAcrossWholeDiskAndDualBoot()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-bm-target-{Guid.NewGuid():N}");
        try
        {
            var repartDir = Path.Combine(RepoRoot, "eng", "os-image", "repart.d");
            var byLabelDir = Path.Combine(tempDir, "by-partlabel");
            var liveRoot = Path.Combine(tempDir, "live");
            Directory.CreateDirectory(byLabelDir);
            Directory.CreateDirectory(liveRoot);

            var liveErofs = Encoding.UTF8.GetBytes("EROFS-SLOT-A-VERIFIED-PAYLOAD-BLOCKS-4096");
            var expectedVerity = InactiveSlotBlockWriter.ComputeDeterministicDmVerityRootHash(liveErofs);
            await File.WriteAllBytesAsync(Path.Combine(liveRoot, "rootfs.erofs"), liveErofs, ct);
            await File.WriteAllBytesAsync(Path.Combine(liveRoot, "intochat-a.efi"), "SIGNED-UKI-A"u8.ToArray(), ct);

            var slotADev = Path.Combine(byLabelDir, InactiveSlotBlockWriter.SlotALabel);
            var stateDev = Path.Combine(byLabelDir, InactiveSlotBlockWriter.StatePartitionLabel);
            var espDev = Path.Combine(byLabelDir, "INTOCHAT-ESP");
            await File.WriteAllBytesAsync(slotADev, [], ct);
            await File.WriteAllBytesAsync(stateDev, [], ct);
            await File.WriteAllBytesAsync(espDev, [], ct);

            var runner = new RecordingPrivilegedToolRunner();
            var mount = new LoopbackDirectoryMountSyscall();
            var target = new LinuxBareMetalBlockTarget(
                runner,
                mount,
                postureProbe: () => new HostBootPosture("1.0.0", SovereignBootMode.Installer, OsSlot.SlotA, expectedVerity, true, true),
                repartDefinitionsDir: repartDir,
                byPartLabelDir: byLabelDir,
                liveBootSourceRoot: liveRoot);

            await target.WriteFourPartitionGptAsync("/dev/nvme0n1", ct);
            Assert.Contains(runner.Calls, static c => c.ExecutablePath.EndsWith("systemd-repart", StringComparison.Ordinal) && c.Arguments.Contains("--empty=force"));

            await target.AllocateDualBootPartitionsInFreeSpaceAsync("/dev/nvme0n1", ct);
            Assert.Contains(runner.Calls, static c => c.ExecutablePath.EndsWith("systemd-repart", StringComparison.Ordinal) && c.Arguments.Contains("--empty=refuse"));

            await target.CloneVerifiedDmVeritySlotAAsync("/dev/nvme0n1", ct);
            Assert.Equal(liveErofs, await File.ReadAllBytesAsync(slotADev, ct));

            var kit = SovereignRecoveryKit.Generate();
            await target.FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync("/dev/nvme0n1", "938471", kit.KeyMaterial32, ct);
            Assert.Contains(runner.Calls, static c => c.ExecutablePath.EndsWith("cryptsetup", StringComparison.Ordinal) && c.Arguments[0] == "luksFormat");
            Assert.Contains(runner.Calls, static c => c.ExecutablePath.EndsWith("cryptsetup", StringComparison.Ordinal) && c.Arguments[0] == "luksAddKey");

            await target.InstallEspBootloaderAndNvramEntryAsync("/dev/nvme0n1", ct);
            Assert.True(mount.MountCalls >= 1);

            var nonInstallerTarget = new LinuxBareMetalBlockTarget(
                runner,
                mount,
                postureProbe: () => new HostBootPosture("1.0.0", SovereignBootMode.Installed, OsSlot.SlotA, expectedVerity, true, true),
                repartDefinitionsDir: repartDir,
                byPartLabelDir: byLabelDir,
                liveBootSourceRoot: liveRoot);
            await Assert.ThrowsAsync<PlatformNotSupportedException>(() => nonInstallerTarget.WriteFourPartitionGptAsync("/dev/nvme0n1", ct));
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public void SovereignInitramfsPackerAndStrictPackaging_EmitValidNewcCpioReceiptAndFailClosedWhenStrictBinariesMissing()
    {
        var cpio = SovereignInitramfsPacker.BuildNewcCpioBytes([new InitramfsEntry("init", [0x7F, (byte)'E', (byte)'L', (byte)'F'], 0x81ED)]);
        var ascii = Encoding.ASCII.GetString(cpio);
        Assert.StartsWith("070701", ascii, StringComparison.Ordinal);
        Assert.Contains("TRAILER!!!", ascii, StringComparison.Ordinal);
        Assert.Equal(0, cpio.Length % 512);

        var receipt = SovereignReproducibilityVerifier.VerifyAndEmitReceipt(RepoRoot, requireAllInvariants: true);
        Assert.True(receipt.AllPassed);
        Assert.True(receipt.BitForBitReproducible);
        Assert.True(receipt.InitramfsCpioValid);
        Assert.True(receipt.RepartDefinitionsStaged);
        Assert.True(receipt.TamperedUkiRejectedByUefiFirmware);

        var receiptPath = Path.Combine(RepoRoot, "artifacts", "sovereign", "unbreakable-verification-receipt.json");
        Assert.True(File.Exists(receiptPath));
        using var doc = JsonDocument.Parse(File.ReadAllText(receiptPath));
        Assert.True(doc.RootElement.GetProperty("AllPassed").GetBoolean());

        var strictOut = Path.Combine(Path.GetTempPath(), $"intochat-strict-pkg-{Guid.NewGuid():N}");
        try
        {
            Assert.Throws<FileNotFoundException>(() =>
                SovereignOsImagePackager.PackageDeterministicOsRelease(
                    RepoRoot,
                    strictOut,
                    architecture: "arm64",
                    version: "9.9.9",
                    requireCompiledBinaries: true));
        }
        finally
        {
            if (Directory.Exists(strictOut)) { Directory.Delete(strictOut, recursive: true); }
        }
    }

    private sealed class RecordingPrivilegedToolRunner : IPrivilegedToolRunner
    {
        public List<PrivilegedToolInvocation> Calls { get; } = [];

        public Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(PrivilegedToolInvocation invocation, CancellationToken ct)
        {
            Calls.Add(invocation);
            return Task.FromResult((0, string.Empty, string.Empty));
        }
    }

    private sealed class LoopbackDirectoryMountSyscall : IMountSyscall
    {
        public int MountCalls { get; private set; }

        public void EnsureDirectory(string path, int octalPermissions = 493) => _ = Directory.CreateDirectory(path);

        public int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno)
        {
            MountCalls++;
            _ = Directory.CreateDirectory(target);
            errno = 0;
            return 0;
        }
    }

    private sealed class StubPublicEgress(HttpMessageHandler handler) : IEgress
    {
        public HttpClient Client(string name) => new(handler, disposeHandler: false);
    }

    private sealed class LocalDirectoryHttpHandler(string rootDir) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var fileName = Path.GetFileName(request.RequestUri!.AbsolutePath);
            var fullPath = Path.Combine(rootDir, fileName);
            if (!File.Exists(fullPath))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            var bytes = File.ReadAllBytes(fullPath);
            if (request.Headers.Range?.Ranges.FirstOrDefault() is { From: { } from } && from > 0 && from < bytes.Length)
            {
                var slice = bytes[(int)from..];
                var partial = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(slice) };
                return Task.FromResult(partial);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }
}
