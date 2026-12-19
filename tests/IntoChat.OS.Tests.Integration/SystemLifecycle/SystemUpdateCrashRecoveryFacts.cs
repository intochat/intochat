using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Host.Boot;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.OS.Tests.Integration.SystemLifecycle;

/// <summary>
/// Integration verification of <see cref="InactiveSlotBlockWriter"/> and <see cref="SystemUpdateNeuron"/>
/// crash-recovery idempotency (#954): simulated mid-stream power cut at 50% leaves <c>/boot</c> (ESP)
/// remounted <c>MS_RDONLY</c> with zero broken <c>+3-0.efi</c> files staged, and retry completes cleanly.
/// </summary>
public sealed class SystemUpdateCrashRecoveryFacts
{
    [Fact]
    public async Task SimulatedPowerCutMidSlotBWriteLeavesBootEspReadOnlyWithoutStagingBrokenUkiAndResumesCleanlyOnRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-ab-crash-{Guid.NewGuid():N}");
        var espRoot = Path.Combine(tempDir, "boot");
        var efiLinux = Path.Combine(espRoot, "EFI", "Linux");
        Directory.CreateDirectory(efiLinux);
        await File.WriteAllTextAsync(Path.Combine(efiLinux, "intochat-a.efi"), "healthy-slot-a-uki", ct);

        try
        {
            var (priv, pub) = Ed25519ReleaseVerifier.GenerateKeyPair();
            var verifier = new Ed25519ReleaseVerifier([pub]);
            var payload = new byte[16 * 4096];
            RandomNumberGenerator.Fill(payload);
            var ukiBytes = Encoding.UTF8.GetBytes("MZ-signed-slot-b-uki-v1.1.0");

            var manifest = Ed25519ReleaseVerifier.SignManifest(
                new SignedOsReleaseManifest(
                    Version: "1.1.0",
                    SecurityEpoch: 2,
                    Architecture: "x86_64",
                    RootfsImageSha256: Convert.ToHexStringLower(SHA256.HashData(payload)),
                    DmVerityRootHash: InactiveSlotBlockWriter.ComputeDeterministicDmVerityRootHash(payload),
                    SignedUkiSha256: Convert.ToHexStringLower(SHA256.HashData(ukiBytes)),
                    CompressedBytes: payload.Length,
                    Ed25519Signature: []),
                priv);

            var mountSpy = new EspMountTracker();
            var partitionProbe = new FaultableStandbyPartitionProbe();
            var writer = new InactiveSlotBlockWriter(verifier, partitionProbe, mountSpy, espRoot);

            // 1. Inject simulated power loss / IOException at 50% of Slot B partition write
            await using (var faultStream = new FaultAtHalfwayStream(payload))
            {
                await Assert.ThrowsAsync<IOException>(() =>
                    writer.WriteAndStageInactiveSlotAsync(manifest, 1, "x86_64", faultStream, ukiBytes, ct));
            }

            // Active Slot A remains intact, zero Slot B UKI was staged, and ESP was never left RW!
            Assert.True(File.Exists(Path.Combine(efiLinux, "intochat-a.efi")));
            Assert.False(File.Exists(Path.Combine(efiLinux, "intochat-b+3-0.efi")));
            Assert.True(mountSpy.IsCurrentlyReadOnly);

            // 2. Also inject a fault during ESP staging (corrupt trailing byte in payload -> verity mismatch)
            var badPayload = (byte[])payload.Clone();
            badPayload[^1] ^= 0x55;
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                writer.WriteAndStageInactiveSlotAsync(manifest, 1, "x86_64", new MemoryStream(badPayload), ukiBytes, ct));
            Assert.False(File.Exists(Path.Combine(efiLinux, "intochat-b+3-0.efi")));
            Assert.True(mountSpy.IsCurrentlyReadOnly);

            // 3. Clean retry succeeds, stages intochat-b+3-0.efi, and remounts ESP MS_RDONLY in finally!
            var stagedSlot = await writer.WriteAndStageInactiveSlotAsync(
                manifest,
                1,
                "x86_64",
                new MemoryStream(payload),
                ukiBytes,
                ct);

            Assert.Equal(OsSlot.SlotB, stagedSlot);
            Assert.True(File.Exists(Path.Combine(efiLinux, "intochat-b+3-0.efi")));
            Assert.True(File.Exists(Path.Combine(efiLinux, "intochat-a.efi")));
            Assert.True(mountSpy.IsCurrentlyReadOnly);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class FaultAtHalfwayStream(byte[] source) : Stream
    {
        private int _pos;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => source.Length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= source.Length / 2)
            {
                throw new IOException("Simulated battery/power loss at 50% partition write.");
            }

            var allowed = Math.Min(count, (source.Length / 2) - _pos);
            Array.Copy(source, _pos, buffer, offset, allowed);
            _pos += allowed;
            return allowed;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class EspMountTracker : IMountSyscall
    {
        public bool IsCurrentlyReadOnly { get; private set; } = true;

        public void EnsureDirectory(string path, int octalPermissions = 493) { }

        public int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno)
        {
            IsCurrentlyReadOnly = (mountFlags & InactiveSlotBlockWriter.MsRdOnly) != 0;
            errno = 0;
            return 0;
        }
    }

    private sealed class FaultableStandbyPartitionProbe : IPartitionLayoutProbe
    {
        private byte[] _slotB = [];

        public SovereignBootMode CurrentBootMode => SovereignBootMode.Installed;
        public OsSlot ActiveSlot => OsSlot.SlotA;

        public IReadOnlyList<PartitionDescriptor> ListSystemPartitions() =>
        [
            new("/dev/nvme0n1p2", InactiveSlotBlockWriter.SlotALabel, IsMounted: true),
            new("/dev/nvme0n1p3", InactiveSlotBlockWriter.SlotBLabel, IsMounted: false),
            new("/dev/nvme0n1p4", InactiveSlotBlockWriter.StatePartitionLabel, IsMounted: true),
        ];

        public Stream OpenRawPartitionWrite(string devicePath) => new CaptureStream(b => _slotB = b);
        public Stream OpenRawPartitionRead(string devicePath) => new MemoryStream(_slotB, writable: false);

        private sealed class CaptureStream(Action<byte[]> commit) : MemoryStream
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    commit(ToArray());
                }

                base.Dispose(disposing);
            }
        }
    }
}
