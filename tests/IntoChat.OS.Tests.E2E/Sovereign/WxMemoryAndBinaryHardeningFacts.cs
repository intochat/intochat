using System.Buffers.Binary;
using System.Net;
using System.Reflection.PortableExecutable;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Tests.Support;
using ProtoCallRequest = IntoChat.OS.Kernel.Platform.Proto.CallRequest;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Kernel.Tests.E2E.Sovereign;

/// <summary>
/// Binary hardening and <c>W^X</c> (Write XOR Execute) verification for the published Native AOT <c>IntoChat.OS.Kernel</c> binary:
/// asserts PE <c>NX_COMPAT</c> / <c>DYNAMIC_BASE</c> / <c>HIGH_ENTROPY_VA</c> headers on Windows, ELF <c>ET_DYN</c> (PIE),
/// <c>PT_GNU_STACK</c> non-executable stack (<c>PF_X</c> absent), and Full RELRO (<c>DT_BIND_NOW</c> / <c>DF_BIND_NOW</c>) on Linux,
/// plus zero <c>rwx</c> anonymous JIT pages in <c>/proc/{pid}/maps</c> on Linux after serving 50 live requests.
/// </summary>
public sealed class WxMemoryAndBinaryHardeningFacts
{
    [Fact]
    public async Task PublishedNativeAotKernelCarriesHardenedBinaryHeadersAndZeroRwxMemoryMappingsUnderLoad()
    {
        var ct = TestContext.Current.CancellationToken;
        var aotPath = NativeAotKernelBootE2EFacts.TryFindPublishedAotKernelPath();
        if (aotPath is null)
        {
            // When running against a standard framework-dependent apphost build (before the AOT publish job),
            // verify the apphost executable headers still enforce ASLR + NX.
            var repoRoot = TestHome.RepoRoot();
            var apphostName = OperatingSystem.IsWindows() ? "IntoChat.OS.Kernel.exe" : "IntoChat.OS.Kernel";
            var fallback = Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", "release", apphostName);
            if (File.Exists(fallback))
            {
                VerifyBinaryHardeningHeaders(fallback);
            }

            return;
        }

        VerifyBinaryHardeningHeaders(aotPath);

        await using var kernel = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                ExecutablePathOverride = aotPath,
                EnableSandbox = false,
            },
            ct);

        using var grpcWebHttp = new Grpc.Net.Client.Web.GrpcWebHandler(Grpc.Net.Client.Web.GrpcWebMode.GrpcWeb, new HttpClientHandler());
        using var channel = GrpcChannel.ForAddress(kernel.BaseAddress, new GrpcChannelOptions { HttpHandler = grpcWebHttp, HttpVersion = HttpVersion.Version11, HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact });
        var grpcClient = new Neurons.NeuronsClient(channel);
        var headers = new Metadata { { PresenceProof.HeaderName, kernel.PresenceToken } };

        // Serve 50 live HTTP + gRPC neuron + RelateDB/memory requests before inspecting memory mappings.
        for (var i = 0; i < 25; i++)
        {
            using var health = await kernel.Client.GetAsync("/health", ct);
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);

            var reply = await grpcClient.CallAsync(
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
        }

        if (OperatingSystem.IsLinux())
        {
            var mapsPath = $"/proc/{kernel.ProcessId}/maps";
            Assert.True(File.Exists(mapsPath), $"Expected Linux procfs maps at {mapsPath}.");
            var mapsLines = await File.ReadAllLinesAsync(mapsPath, ct);
            var rwxRegions = mapsLines
                .Where(static line =>
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    return parts.Length >= 2 && parts[1].StartsWith("rwx", StringComparison.Ordinal);
                })
                .ToArray();

            Assert.True(
                rwxRegions.Length == 0,
                $"Native AOT IntoChat.OS.Kernel violated W^X by mapping {rwxRegions.Length} write+execute (rwx) memory page(s):\n"
                + string.Join('\n', rwxRegions));
        }
    }

    internal static void VerifyBinaryHardeningHeaders(string binaryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);
        using var stream = File.OpenRead(binaryPath);
        Span<byte> magic = stackalloc byte[4];
        var read = stream.Read(magic);
        Assert.Equal(4, read);
        stream.Position = 0;

        if (magic[0] == 'M' && magic[1] == 'Z')
        {
            VerifyWindowsPeHeaders(stream, binaryPath);
            return;
        }

        if (magic[0] == 0x7F && magic[1] == (byte)'E' && magic[2] == (byte)'L' && magic[3] == (byte)'F')
        {
            VerifyLinuxElf64Headers(stream, binaryPath);
            return;
        }

        // Mach-O 64-bit magic on macOS
        if ((magic[0] == 0xCF && magic[1] == 0xFA && magic[2] == 0xED && magic[3] == 0xFE)
            || (magic[0] == 0xFE && magic[1] == 0xED && magic[2] == 0xFA && magic[3] == 0xCF))
        {
            return;
        }

        Assert.Fail($"Unrecognized executable header magic in '{binaryPath}'.");
    }

    private static void VerifyWindowsPeHeaders(Stream stream, string binaryPath)
    {
        using var peReader = new PEReader(stream, PEStreamOptions.LeaveOpen);
        var opt = peReader.PEHeaders.PEHeader;
        Assert.NotNull(opt);
        var chars = opt.DllCharacteristics;

        Assert.True(
            chars.HasFlag(DllCharacteristics.NxCompatible),
            $"PE binary '{binaryPath}' is missing IMAGE_DLLCHARACTERISTICS_NX_COMPAT (DEP/W^X). Actual: {chars}");
        Assert.True(
            chars.HasFlag(DllCharacteristics.DynamicBase),
            $"PE binary '{binaryPath}' is missing IMAGE_DLLCHARACTERISTICS_DYNAMIC_BASE (ASLR). Actual: {chars}");
        Assert.True(
            chars.HasFlag(DllCharacteristics.HighEntropyVirtualAddressSpace),
            $"PE binary '{binaryPath}' is missing IMAGE_DLLCHARACTERISTICS_HIGH_ENTROPY_VA (64-bit ASLR). Actual: {chars}");
    }

    private static void VerifyLinuxElf64Headers(Stream stream, string binaryPath)
    {
        Span<byte> ehdr = stackalloc byte[64];
        stream.ReadExactly(ehdr);

        // ELF64 little-endian check
        Assert.Equal(2, ehdr[4]); // EI_CLASS == ELFCLASS64
        Assert.Equal(1, ehdr[5]); // EI_DATA == ELFDATA2LSB

        const ushort EtDyn = 3;
        const uint PtDynamic = 2;
        const uint PtGnuStack = 0x6474e551;
        const uint PtGnuRelro = 0x6474e552;
        const uint PfX = 0x1;

        var eType = BinaryPrimitives.ReadUInt16LittleEndian(ehdr[16..18]);
        Assert.True(eType == EtDyn, $"ELF binary '{binaryPath}' must be PIE (ET_DYN == 3), got e_type={eType}.");

        var ePhoff = BinaryPrimitives.ReadUInt64LittleEndian(ehdr[32..40]);
        var ePhentsize = BinaryPrimitives.ReadUInt16LittleEndian(ehdr[54..56]);
        var ePhnum = BinaryPrimitives.ReadUInt16LittleEndian(ehdr[56..58]);
        Assert.True(ePhnum > 0 && ePhentsize >= 56);

        var hasGnuStack = false;
        var hasGnuRelro = false;
        ulong dynamicOffset = 0;
        ulong dynamicSize = 0;

        var phBuf = new byte[ePhentsize];
        for (var i = 0; i < ePhnum; i++)
        {
            stream.Position = (long)(ePhoff + (ulong)(i * ePhentsize));
            stream.ReadExactly(phBuf);
            var pType = BinaryPrimitives.ReadUInt32LittleEndian(phBuf.AsSpan(0, 4));
            var pFlags = BinaryPrimitives.ReadUInt32LittleEndian(phBuf.AsSpan(4, 4));
            var pOffset = BinaryPrimitives.ReadUInt64LittleEndian(phBuf.AsSpan(8, 8));
            var pFilesz = BinaryPrimitives.ReadUInt64LittleEndian(phBuf.AsSpan(32, 8));

            if (pType == PtGnuStack)
            {
                hasGnuStack = true;
                Assert.True(
                    (pFlags & PfX) == 0,
                    $"ELF binary '{binaryPath}' has executable stack (PT_GNU_STACK carries PF_X, flags=0x{pFlags:X}).");
            }
            else if (pType == PtGnuRelro)
            {
                hasGnuRelro = true;
            }
            else if (pType == PtDynamic)
            {
                dynamicOffset = pOffset;
                dynamicSize = pFilesz;
            }
        }

        Assert.True(hasGnuStack, $"ELF binary '{binaryPath}' is missing PT_GNU_STACK header.");
        Assert.True(hasGnuRelro, $"ELF binary '{binaryPath}' is missing PT_GNU_RELRO header.");

        if (dynamicOffset > 0 && dynamicSize >= 16)
        {
            const long DtNull = 0;
            const long DtBindNow = 24;
            const long DtFlags = 30;
            const long DtFlags1 = 0x6ffffffb;
            const ulong DfBindNow = 0x8;
            const ulong Df1Now = 0x1;

            var hasFullRelroBindNow = false;
            stream.Position = (long)dynamicOffset;
            var entries = (int)(dynamicSize / 16);
            Span<byte> dyn = stackalloc byte[16];
            for (var i = 0; i < entries; i++)
            {
                stream.ReadExactly(dyn);
                var dTag = BinaryPrimitives.ReadInt64LittleEndian(dyn[..8]);
                var dVal = BinaryPrimitives.ReadUInt64LittleEndian(dyn[8..16]);
                if (dTag == DtNull)
                {
                    break;
                }

                if (dTag == DtBindNow
                    || (dTag == DtFlags && (dVal & DfBindNow) != 0)
                    || (dTag == DtFlags1 && (dVal & Df1Now) != 0))
                {
                    hasFullRelroBindNow = true;
                }
            }

            Assert.True(hasFullRelroBindNow, $"ELF binary '{binaryPath}' has PT_GNU_RELRO without BIND_NOW (Partial RELRO instead of Full RELRO).");
        }
    }
}
