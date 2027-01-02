using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Sdk.Storage;
using IntoChat.Software.Files;
using IntoChat.Software.Files.Contracts;
using IntoChat.Telemetry;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Kernel;

// Counts bytes read and allocated in the whole process, so no other test may run beside it.
[CollectionDefinition(nameof(ConnectionStorageLocalDiskStreamingFacts), DisableParallelization = true)]
public sealed class ConnectionStorageLocalDiskStreamingCollection;

[Collection(nameof(ConnectionStorageLocalDiskStreamingFacts))]
public sealed class ConnectionStorageLocalDiskStreamingFacts
{
    [Fact]
    public async Task OpenRead_StreamsMultiMegabyteLocalFileWithLinearDiskIoAndBoundedAllocation()
    {
        var ct = TestContext.Current.CancellationToken;
        const int fileSize = 8 * 1024 * 1024; // 8 MiB (32 chunks of 256 KiB)
        var tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-conn-stream-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var filePath = Path.Combine(tempRoot, "payload.bin");
            var expectedBytes = new byte[fileSize];
            for (var i = 0; i < expectedBytes.Length; i++)
            {
                expectedBytes[i] = (byte)((i * 131 + 7) & 0xFF);
            }

            await File.WriteAllBytesAsync(filePath, expectedBytes, ct);
            var expectedHash = SHA256.HashData(expectedBytes);

            await using var harness = await SoftwareTestHarness<FilesSoftware>.StartAsync(
                SoftwareRuntimeMode.OrleansTestCluster,
                defaultBrain: "alice",
                ct: ct);

            var localDisk = harness.Get<ILocalDiskStorage>();
            await localDisk.ConfigureRootsAsync([tempRoot], ct);

            var connectionStorage = new ConnectionStorage(localDisk);

            // Warm up grain/serialization paths with a small read before measuring I/O and allocations.
            _ = await connectionStorage.Read(new ItemId(filePath), new ByteRange(0, 16), ct);

            long localIoBytes = 0;
            using var listener = new MeterListener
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
                        Interlocked.Add(ref localIoBytes, measurement);
                        break;
                    }
                }
            });
            listener.Start();

            var beforeAlloc = GC.GetTotalAllocatedBytes(precise: true);

            byte[] actualHash;
            long totalStreamed = 0;
            await using (var readStream = await connectionStorage.OpenRead(new ItemId(filePath), range: null, ct))
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[64 * 1024];
                int read;
                while ((read = await readStream.Content.ReadAsync(buffer, ct)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    totalStreamed += read;
                }

                actualHash = sha.GetHashAndReset();
            }

            var allocated = GC.GetTotalAllocatedBytes(precise: true) - beforeAlloc;
            var recordedIo = Volatile.Read(ref localIoBytes);

            Assert.Equal(fileSize, totalStreamed);
            Assert.Equal(expectedHash, actualHash);
            // Linear streaming reads 8 MiB from disk; full-file reads per 256 KiB chunk would read 32 * 8 MiB = 256 MiB.
            Assert.InRange(recordedIo, fileSize, fileSize * 2L);
            // Bounded heap allocation stays far below the 256 MiB quadratic regression threshold.
            Assert.True(allocated < 128L * 1024 * 1024, $"Expected bounded linear heap allocation (< 128 MiB) when streaming 8 MiB file, but observed {allocated:N0} bytes.");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
