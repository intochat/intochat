using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Contracts.Decisions;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Modules.Workspace.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Decisions;

public sealed partial class EntityPerceptionAndContractFacts
{
    private static async Task<(string White, string Complex, string Green, string Navy)> SeedPerceptionFixtureFilesAsync(string tempDir)
    {
        var whitePath = Path.Combine(tempDir, "studio-product.png");
        var complexPath = Path.Combine(tempDir, "complex-scene.png");
        var greenPath = Path.Combine(tempDir, "chroma-green.png");
        var navyPath = Path.Combine(tempDir, "dark-navy.png");

        await File.WriteAllBytesAsync(whitePath, BuildWhiteCenterPng(), Ct);
        await File.WriteAllBytesAsync(complexPath, BuildComplexNoisePng(), Ct);
        await File.WriteAllBytesAsync(greenPath, BuildSolidBorderPng((20, 235, 30, 255)), Ct);
        await File.WriteAllBytesAsync(navyPath, BuildSolidBorderPng((28, 42, 96, 255)), Ct);
        await WriteSampleProjectFixtureAsync(tempDir);
        return (whitePath, complexPath, greenPath, navyPath);
    }

    private static byte[] BuildWhiteCenterPng() => BuildUncompressedRgbaPng(32, 32, static (x, y) =>
        x is >= 10 and <= 22 && y is >= 10 and <= 22 ? ((byte)20, (byte)60, (byte)180, (byte)255) : ((byte)255, (byte)255, (byte)255, (byte)255));

    private static byte[] BuildComplexNoisePng() => BuildUncompressedRgbaPng(32, 32, static (x, y) =>
        ((byte)((x * 53 + y * 97) % 255), (byte)((x * 131 + y * 29) % 255), (byte)((x * 17 + y * 193) % 255), 255));

    private static byte[] BuildSolidBorderPng((byte R, byte G, byte B, byte A) border) => BuildUncompressedRgbaPng(8, 8, (x, y) =>
        x is >= 3 and <= 4 && y is >= 3 and <= 4 ? ((byte)200, (byte)80, (byte)40, (byte)255) : border);

    private static async Task WriteSampleProjectFixtureAsync(string tempDir)
    {
        await File.WriteAllTextAsync(Path.Combine(tempDir, "Sample.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><PublishAot>true</PublishAot></PropertyGroup><ItemGroup><PackageReference Include=\"Microsoft.Orleans.Server\" /><PackageReference Include=\"Aspire.Hosting.AppHost\" /></ItemGroup></Project>", Ct);
        await File.WriteAllTextAsync(Path.Combine(tempDir, "pubspec.yaml"), "name: sample_app\ndependencies:\n  flutter:\n    sdk: flutter\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(tempDir, "Worker.cs"), "namespace Demo; public sealed class Worker {}", Ct);
    }

    private static async Task WarmUpPerceptionAsync(EntityPerceptionService service, string whitePath, string complexPath, string tempDir)
    {
        for (var w = 0; w < 32; w++)
        {
            _ = await service.InspectImageAsync(whitePath, Ct);
            _ = await service.InspectImageAsync(complexPath, Ct);
            _ = await service.InspectCodeTaskAsync(tempDir, "Build Aspire + Orleans + Flutter AOT module", Ct);
        }
    }

    private static async Task AssertSpectralAndCodeVectorsAsync(
        EntityPerceptionService service, string whitePath, string complexPath, string greenPath, string navyPath, string tempDir)
    {
        var (whiteVec, whiteMs) = await MeasureMedianAsync(() => service.InspectImageAsync(whitePath, Ct));
        var (complexVec, complexMs) = await MeasureMedianAsync(() => service.InspectImageAsync(complexPath, Ct));
        var greenVec = await service.InspectImageAsync($"Process raster asset '{greenPath}' (chroma green) for foreground extraction.", Ct);
        var navyVec = await service.InspectImageAsync($"Process raster asset '{navyPath}' (dark navy) for foreground extraction.", Ct);
        var (codeVec, codeMs) = await MeasureMedianAsync(() => service.InspectCodeTaskAsync(tempDir, "Refactor Orleans grain and Flutter NativeAOT view across csproj and pubspec", Ct));

        Assert.True(SimdOutcomeSlab.CosineSimilarity(greenVec.Vector, navyVec.Vector) < 0.90f, "Chroma green and dark navy PNGs must separate cleanly in image-spectral-64.");
        Assert.True(SimdOutcomeSlab.CosineSimilarity(whiteVec.Vector, greenVec.Vector) < 0.92f, "White studio and chroma green PNGs must separate cleanly in image-spectral-64.");
        AssertImageMetrics(whiteVec, whiteMs, expectedFastBackdrop: true);
        AssertImageMetrics(complexVec, complexMs, expectedFastBackdrop: false);
        AssertCodeMetrics(codeVec, codeMs);
    }

    private static void AssertImageMetrics(EntityPerceptionVector vec, double medianMs, bool expectedFastBackdrop)
    {
        Assert.Equal("image-spectral-64", vec.Representation);
        Assert.Equal(64, vec.Vector.Length);
        Assert.Equal(expectedFastBackdrop, vec.FastBackdropCandidate);
        Assert.True(medianMs < 10.0, $"Expected PNG inspection < 10.0 ms median, measured {medianMs:F4} ms.");
    }

    private static void AssertCodeMetrics(EntityPerceptionVector codeVec, double codeMs)
    {
        Assert.Equal("code-stack-768", codeVec.Representation);
        Assert.Equal(768, codeVec.Vector.Length);
        Assert.NotNull(codeVec.DetectedSdks);
        Assert.Contains("PublishAot", codeVec.DetectedSdks!);
        Assert.Contains("Microsoft.Orleans", codeVec.DetectedSdks!);
        Assert.Contains("Aspire", codeVec.DetectedSdks!);
        Assert.Contains("Flutter", codeVec.DetectedSdks!);
        Assert.True(codeVec.EstimatedFileFanOut >= 3);
        Assert.True(codeMs < 10.0, $"Expected code-stack-768 inspection < 10.0 ms median, measured {codeMs:F4} ms.");
    }

    private static void AssertDiscoveredEntityContracts()
    {
        var discovered = ConnectedModuleSatisfaction.DiscoverEntityContracts(
            typeof(IDocumentationEntity).Assembly,
            typeof(ISourceControlEntity).Assembly);
        Assert.Contains("entity.docs.official", discovered);
        Assert.Contains("entity.vcs", discovered);
        Assert.Contains("entity.canvas.raster", discovered);
    }

    private static void AssertAdapterResolution()
    {
        ConnectionSummary[] connections =
        [
            new("mcp", "microsoft-learn", "mcp:learn", "connected", null, null) { Provides = ["tool"], Order = 0 },
            new("github", "octocat", "github:main", "connected", "octocat", null) { Provides = ["repo"], Order = 1 },
            new("mcp", "context7-expired", "mcp:c7", "expired", null, null) { Provides = ["tool"], Order = 2 },
        ];
        Assert.True(ConnectedModuleSatisfaction.Satisfies(connections, "entity.docs.official"));
        Assert.True(ConnectedModuleSatisfaction.Satisfies(connections, "entity.vcs"));
        Assert.False(ConnectedModuleSatisfaction.Satisfies(connections.Skip(2), "entity.docs.official"));

        var docsAdapters = ConnectedModuleSatisfaction.ResolveEntityAdapters(connections, "entity.docs.official");
        Assert.Single(docsAdapters);
        Assert.Equal(EntityAdapterBindingKind.Mcp, docsAdapters[0].Kind);
    }

    private static TestOS CreateEntityRoutingOs(IServiceProvider services)
    {
        var os = TestOS.Local(o => { o.DefaultBrain = OwnerBrain; o.Services = services; });
        os.Register<EntityPerceptionNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<DocumentationEntityRouterNeuron>();
        os.Register<SourceControlEntityRouterNeuron>();
        os.Register<RasterCanvasEntityRouterNeuron>();
        return os;
    }

    private static async Task AssertRoutedEntityGrainsAsync(TestOS os)
    {
        var docsEntity = os.Brain.Get<IDocumentationEntity>();
        var docHits = await docsEntity.SearchOfficialDocsAsync("Orleans persistence", maxResults: 3, Ct);
        Assert.NotEmpty(docHits);
        Assert.All(docHits, static h => Assert.False(string.IsNullOrWhiteSpace(h.Url)));

        var vcsEntity = os.Brain.Get<ISourceControlEntity>();
        Assert.NotNull(await vcsEntity.ListChangedFilesAsync(Directory.GetCurrentDirectory(), Ct));

        var canvasEntity = os.Brain.Get<IRasterCanvasEntity>();
        Assert.NotNull(await canvasEntity.ReadLayerMetricsAsync("data:image/png;base64,iVBORw0KGgo=", Ct));

        var perceptionGrain = os.Brain.Get<IEntityPerception>();
        var grainCodeVec = await perceptionGrain.InspectCodeTaskAsync(string.Empty, "Enable PublishAot and Orleans grains", Ct);
        Assert.Equal("code-stack-768", grainCodeVec.Representation);
    }

    private static void AssertArchitectBundleCompiles()
    {
        var architectBundle = SeniorCSharpDddArchitectSkill.Bundle;
        Assert.NotEmpty(architectBundle.Scripts);
        foreach (var script in architectBundle.Scripts)
        {
            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
            Assert.True(compiled.Succeeded, $"Script '{script.ScriptId}' failed compilation: {string.Join("; ", compiled.Errors)}");
        }
        Assert.NotEmpty(architectBundle.FeatureFiles);
        Assert.Contains("Scenario:", architectBundle.FeatureFiles[0].Content, StringComparison.Ordinal);
    }

    private static byte[] BuildUncompressedRgbaPng(int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        using var rawStream = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            rawStream.WriteByte(0);
            for (var x = 0; x < width; x++)
            {
                var p = pixel(x, y);
                rawStream.Write([p.R, p.G, p.B, p.A]);
            }
        }
        return EncodePngFromRaw(width, height, CompressZlibRaw(rawStream));
    }

    private static byte[] CompressZlibRaw(MemoryStream rawStream)
    {
        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.NoCompression, leaveOpen: true))
        {
            zlib.Write(rawStream.ToArray(), 0, (int)rawStream.Length);
        }
        return idatMs.ToArray();
    }

    private static byte[] EncodePngFromRaw(int width, int height, byte[] compressedIdat)
    {
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, compressedIdat);
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, data.Length);
        output.Write(buf);
        output.Write(chunkType);
        output.Write(data);
        var crcInput = new byte[chunkType.Length + data.Length];
        chunkType.CopyTo(crcInput);
        data.CopyTo(crcInput.AsSpan(chunkType.Length));
        Crc32.Hash(crcInput, buf);
        BinaryPrimitives.WriteUInt32BigEndian(buf, BinaryPrimitives.ReadUInt32LittleEndian(buf));
        output.Write(buf);
    }

    private static async Task<(EntityPerceptionVector Result, double MedianMs)> MeasureMedianAsync(Func<Task<EntityPerceptionVector>> action)
    {
        const int runs = 9;
        var times = new double[runs];
        EntityPerceptionVector last = null!;
        for (var i = 0; i < runs; i++)
        {
            last = await action();
            times[i] = last.ElapsedMs;
        }
        Array.Sort(times);
        return (last, times[runs / 2]);
    }

    private sealed class ThrowingOrchestratorSlotPool : ICompartmentSlotPool
    {
        private static OrchestratorIpcException Unavailable() => new("daemon_unavailable", "Orchestrator daemon is not running.");
        public Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default) => Task.FromException<CompartmentPoolSnapshot>(Unavailable());
        public Task<CompartmentSlotLease> AcquireAsync(string holder, string projectSlugOrPath, string? branchName = null, IReadOnlyList<string>? extraAllowedHosts = null, CancellationToken ct = default) => throw Unavailable();
        public Task<CompartmentExecResult> ExecAsync(string holder, string slotId, IReadOnlyList<string> command, string? workingDirectory = null, CancellationToken ct = default) => throw Unavailable();
        public Task<string> ReadReadOnlyMainFileAsync(string projectSlugOrPath, string relativePath, int? startLine = null, int? endLine = null, CancellationToken ct = default) => throw Unavailable();
        public Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default) => throw Unavailable();
        public Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default) => throw Unavailable();
        public Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default) => Task.CompletedTask;
    }
}
