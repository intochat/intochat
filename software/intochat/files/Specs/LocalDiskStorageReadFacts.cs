using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Software.Files.Internal;
using IntoChat.Telemetry;
using Xunit;

namespace IntoChat.Software.Files.Specs;

// Counts bytes read and allocated in the whole process, so no other test may run beside it.
[CollectionDefinition(nameof(LocalDiskStorageReadFacts), DisableParallelization = true)]
public sealed class LocalDiskStorageReadCollection;

[Collection(nameof(LocalDiskStorageReadFacts))]
public sealed class LocalDiskStorageReadFacts : IDisposable
{
    private readonly string _tempRoot;
    private readonly LocalDiskStorage _storage;

    public LocalDiskStorageReadFacts()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-local-read-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);

        var state = new InMemoryPersistentState<LocalDiskMountState>();
        state.State.ConsentedRoots = [PathConfinement.Normalize(_tempRoot)];
        _storage = new LocalDiskStorage(state);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private string WriteTestFile(string relativeName, byte[] data)
    {
        var path = Path.Combine(_tempRoot, relativeName);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static byte[] MakeDeterministicBytes(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)((i * 31 + 17) & 0xFF);
        }

        return data;
    }

    [Fact]
    public async Task Read_WithNullRange_ReturnsFullFileAndMediaType()
    {
        var ct = TestContext.Current.CancellationToken;
        var expected = MakeDeterministicBytes(4096);
        var path = WriteTestFile("doc.txt", expected);

        var content = await _storage.Read(new ItemId(path), range: null, ct);

        Assert.Equal(expected, content.Bytes.ToArray());
        Assert.Equal("text/plain", content.MediaType);
        Assert.Equal(expected.LongLength, content.TotalLength);
    }

    [Fact]
    public async Task Read_WithPrefixRange_ReturnsOnlyRequestedPrefix()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = MakeDeterministicBytes(100_000);
        var path = WriteTestFile("prefix.bin", data);

        var content = await _storage.Read(new ItemId(path), new ByteRange(0, 65_536), ct);

        Assert.Equal(65_536, content.Bytes.Length);
        Assert.Equal(data.AsSpan(0, 65_536).ToArray(), content.Bytes.ToArray());
        Assert.Equal("application/octet-stream", content.MediaType);
        Assert.Equal(data.LongLength, content.TotalLength);
    }

    [Fact]
    public async Task Read_WithMiddleRange_ReturnsExactSlice()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = MakeDeterministicBytes(10_000);
        var path = WriteTestFile("middle.md", data);

        var content = await _storage.Read(new ItemId(path), new ByteRange(1234, 2500), ct);

        Assert.Equal(2500, content.Bytes.Length);
        Assert.Equal(data.AsSpan(1234, 2500).ToArray(), content.Bytes.ToArray());
        Assert.Equal("text/markdown", content.MediaType);
        Assert.Equal(data.LongLength, content.TotalLength);
    }

    [Fact]
    public async Task Read_WithOpenEndedRange_ReadsFromOffsetToEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = MakeDeterministicBytes(8192);
        var path = WriteTestFile("open.json", data);

        var content = await _storage.Read(new ItemId(path), new ByteRange(6000, null), ct);

        Assert.Equal(2192, content.Bytes.Length);
        Assert.Equal(data.AsSpan(6000, 2192).ToArray(), content.Bytes.ToArray());
        Assert.Equal("application/json", content.MediaType);
        Assert.Equal(data.LongLength, content.TotalLength);
    }

    [Fact]
    public async Task Read_WithOffsetPastEndOfFile_ReturnsEmptyAndSkipsTelemetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = MakeDeterministicBytes(1024);
        var path = WriteTestFile("eof.txt", data);

        using var listener = CaptureLocalIoBytes(out var getBytes);

        var content = await _storage.Read(new ItemId(path), new ByteRange(5000, 128), ct);

        Assert.True(content.Bytes.IsEmpty);
        Assert.Equal("text/plain", content.MediaType);
        Assert.Equal(data.LongLength, content.TotalLength);
        Assert.Equal(0, getBytes());
    }

    [Fact]
    public async Task Read_WithLengthExceedingRemainingBytes_ClampsToRemaining()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = MakeDeterministicBytes(1024);
        var path = WriteTestFile("clamp.bin", data);

        var content = await _storage.Read(new ItemId(path), new ByteRange(900, 5000), ct);

        Assert.Equal(124, content.Bytes.Length);
        Assert.Equal(data.AsSpan(900, 124).ToArray(), content.Bytes.ToArray());
        Assert.Equal(data.LongLength, content.TotalLength);
    }

    [Fact]
    public async Task Read_WithZeroLength_ReturnsEmptyAndSkipsTelemetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = MakeDeterministicBytes(512);
        var path = WriteTestFile("zero.txt", data);

        using var listener = CaptureLocalIoBytes(out var getBytes);

        var zeroContent = await _storage.Read(new ItemId(path), new ByteRange(10, 0), ct);

        Assert.True(zeroContent.Bytes.IsEmpty);
        Assert.Equal("text/plain", zeroContent.MediaType);
        Assert.Equal(data.LongLength, zeroContent.TotalLength);
        Assert.Equal(0, getBytes());
    }

    [Fact]
    public async Task Read_WithLongMaxLength_ClampsToRemainingWithoutOverflow()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = MakeDeterministicBytes(256);
        var path = WriteTestFile("longmax.bin", data);

        var content = await _storage.Read(new ItemId(path), new ByteRange(10, long.MaxValue), ct);

        Assert.Equal(246, content.Bytes.Length);
        Assert.Equal(data.AsSpan(10, 246).ToArray(), content.Bytes.ToArray());
    }

    [Theory]
    [InlineData(3_000_000_000L, 5_000_000_000L, 2_147_483_591)]
    [InlineData(long.MaxValue, 5_000_000_000L, 2_147_483_591)]
    [InlineData(5_000L, 124L, 124)]
    [InlineData(5_000L, 0L, 0)]
    [InlineData(-1L, 124L, 0)]
    [InlineData(null, 5_000_000_000L, 64 * 1024 * 1024)]
    [InlineData(null, 124L, 124)]
    public void BytesToRead_StaysWithinTheFileAndOneArray(long? requested, long remaining, int expected)
        => Assert.Equal(expected, LocalDiskStorage.BytesToRead(requested, remaining));

    [Fact]
    public async Task Read_OutsideConsentedRoot_ThrowsConfinementDenied()
    {
        var ct = TestContext.Current.CancellationToken;
        var outside = Path.Combine(Path.GetTempPath(), $"outside-{Guid.NewGuid():N}.txt");

        await Assert.ThrowsAsync<ConfinementDenied>(() => _storage.Read(new ItemId(outside), new ByteRange(0, 16), ct));
    }

    [Fact]
    public async Task Read_MissingFileInsideConsentedRoot_ThrowsFileNotFoundException()
    {
        var ct = TestContext.Current.CancellationToken;
        var missing = Path.Combine(_tempRoot, "does-not-exist.txt");

        await Assert.ThrowsAsync<FileNotFoundException>(() => _storage.Read(new ItemId(missing), new ByteRange(0, 16), ct));
    }

    [Fact]
    public async Task Read_PrefixOnMultiMegabyteFile_HasBoundedAllocationAndExactTelemetry()
    {
        var ct = TestContext.Current.CancellationToken;
        const int fileSize = 16 * 1024 * 1024; // 16 MiB
        const int prefixSize = 65_536; // 64 KiB
        var path = Path.Combine(_tempRoot, "large-prefix.bin");

        var expectedPrefix = MakeDeterministicBytes(prefixSize);
        await using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(fileSize);
            await fs.WriteAsync(expectedPrefix, ct);
        }

        // Warm up JIT/handle paths on a tiny read before measuring allocations.
        _ = await _storage.Read(new ItemId(path), new ByteRange(0, 16), ct);

        using var listener = CaptureLocalIoBytes(out var getBytes);
        var beforeAlloc = GC.GetTotalAllocatedBytes(precise: true);

        var content = await _storage.Read(new ItemId(path), new ByteRange(0, prefixSize), ct);

        var allocated = GC.GetTotalAllocatedBytes(precise: true) - beforeAlloc;
        var recordedIo = getBytes();

        Assert.Equal(prefixSize, content.Bytes.Length);
        Assert.Equal(SHA256.HashData(expectedPrefix), SHA256.HashData(content.Bytes.Span));
        Assert.Equal(fileSize, content.TotalLength);
        Assert.InRange(recordedIo, prefixSize, 1024 * 1024);
        // Full-file reading would allocate at least 16 MiB; range reading allocates ~64 KiB plus minor async overhead.
        Assert.True(allocated < 4 * 1024 * 1024, $"Expected bounded heap allocation (< 4 MiB) for 64 KiB prefix read on 16 MiB file, but observed {allocated:N0} bytes.");
    }

    private static MeterListener CaptureLocalIoBytes(out Func<long> getTotal)
    {
        long total = 0;
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.storage.io_bytes")
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == "source" && string.Equals(tag.Value?.ToString(), "local", StringComparison.Ordinal))
                {
                    Interlocked.Add(ref total, measurement);
                    break;
                }
            }
        });
        listener.Start();
        getTotal = () => Volatile.Read(ref total);
        return listener;
    }
}
