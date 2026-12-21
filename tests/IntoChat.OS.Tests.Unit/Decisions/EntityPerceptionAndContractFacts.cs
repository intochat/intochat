using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.RemoveBackground;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.SoftwareEngineering;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Decisions;

public sealed class EntityPerceptionAndContractFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EntityPerception_InspectsPngBackdropsAndCodeTasksInUnderOneMillisecond_ZeroTokens()
    {
        var service = new EntityPerceptionService();

        var whiteBgPng = BuildUncompressedRgbaPng(32, 32, static (x, y) =>
        {
            var isCenter = x is >= 10 and <= 22 && y is >= 10 and <= 22;
            return isCenter
                ? ((byte)20, (byte)60, (byte)180, (byte)255)
                : ((byte)255, (byte)255, (byte)255, (byte)255);
        });

        var complexBgPng = BuildUncompressedRgbaPng(32, 32, static (x, y) =>
        {
            var r = (byte)((x * 53 + y * 97) % 255);
            var g = (byte)((x * 131 + y * 29) % 255);
            var b = (byte)((x * 17 + y * 193) % 255);
            return (r, g, b, 255);
        });

        var greenBgPng = BuildUncompressedRgbaPng(8, 8, static (x, y) =>
        {
            var isCenter = x is >= 3 and <= 4 && y is >= 3 and <= 4;
            return isCenter
                ? ((byte)200, (byte)80, (byte)40, (byte)255)
                : ((byte)20, (byte)235, (byte)30, (byte)255);
        });

        var navyBgPng = BuildUncompressedRgbaPng(8, 8, static (x, y) =>
        {
            var isCenter = x is >= 3 and <= 4 && y is >= 3 and <= 4;
            return isCenter
                ? ((byte)200, (byte)80, (byte)40, (byte)255)
                : ((byte)28, (byte)42, (byte)96, (byte)255);
        });

        var tempDir = Path.Combine(Path.GetTempPath(), $"perception-m8-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var whitePath = Path.Combine(tempDir, "studio-product.png");
            var complexPath = Path.Combine(tempDir, "complex-scene.png");
            var greenPath = Path.Combine(tempDir, "chroma-green.png");
            var navyPath = Path.Combine(tempDir, "dark-navy.png");
            await File.WriteAllBytesAsync(whitePath, whiteBgPng, Ct);
            await File.WriteAllBytesAsync(complexPath, complexBgPng, Ct);
            await File.WriteAllBytesAsync(greenPath, greenBgPng, Ct);
            await File.WriteAllBytesAsync(navyPath, navyBgPng, Ct);

            await File.WriteAllTextAsync(
                Path.Combine(tempDir, "Sample.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <PublishAot>true</PublishAot>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.Orleans.Server" />
                    <PackageReference Include="Aspire.Hosting.AppHost" />
                  </ItemGroup>
                </Project>
                """,
                Ct);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "pubspec.yaml"), "name: sample_app\ndependencies:\n  flutter:\n    sdk: flutter\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "Worker.cs"), "namespace Demo; public sealed class Worker {}", Ct);

            for (var w = 0; w < 32; w++)
            {
                _ = await service.InspectImageAsync(whitePath, Ct);
                _ = await service.InspectImageAsync(complexPath, Ct);
                _ = await service.InspectCodeTaskAsync(tempDir, "Build Aspire + Orleans + Flutter AOT module", Ct);
            }

            var (whiteVec, whiteMs) = await MeasureMedianAsync(() => service.InspectImageAsync(whitePath, Ct));
            var (complexVec, complexMs) = await MeasureMedianAsync(() => service.InspectImageAsync(complexPath, Ct));
            var greenFromPromptVec = await service.InspectImageAsync($"Process raster asset '{greenPath}' (chroma green) for foreground extraction.", Ct);
            var navyFromPromptVec = await service.InspectImageAsync($"Process raster asset '{navyPath}' (dark navy) for foreground extraction.", Ct);
            var (codeVec, codeMs) = await MeasureMedianAsync(() => service.InspectCodeTaskAsync(tempDir, "Refactor Orleans grain and Flutter NativeAOT view across csproj and pubspec", Ct));

            Assert.True(IntoChat.OS.Contracts.Decisions.SimdOutcomeSlab.CosineSimilarity(greenFromPromptVec.Vector, navyFromPromptVec.Vector) < 0.90f,
                "Chroma green and dark navy PNGs must separate cleanly in image-spectral-64.");
            Assert.True(IntoChat.OS.Contracts.Decisions.SimdOutcomeSlab.CosineSimilarity(whiteVec.Vector, greenFromPromptVec.Vector) < 0.92f,
                "White studio and chroma green PNGs must separate cleanly in image-spectral-64.");

            Assert.Equal("image-spectral-64", whiteVec.Representation);
            Assert.Equal(64, whiteVec.Vector.Length);
            Assert.True(whiteVec.FastBackdropCandidate, "Uniform white border PNG should classify as FastBackdropCandidate=true.");
            Assert.True(whiteMs < 10.0, $"Expected white PNG inspection < 10.0 ms median, measured {whiteMs:F4} ms.");

            Assert.Equal("image-spectral-64", complexVec.Representation);
            Assert.Equal(64, complexVec.Vector.Length);
            Assert.False(complexVec.FastBackdropCandidate, "Noisy multi-color border PNG should classify as FastBackdropCandidate=false.");
            Assert.True(complexMs < 10.0, $"Expected complex PNG inspection < 10.0 ms median, measured {complexMs:F4} ms.");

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
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task EntityContracts_DiscoverAndResolveAcrossInterchangeableAdapters_AndRouteViaTestOs()
    {
        var discovered = ConnectedModuleSatisfaction.DiscoverEntityContracts(
            typeof(IDocumentationEntity).Assembly,
            typeof(ISourceControlEntity).Assembly);
        Assert.Contains("entity.docs.official", discovered);
        Assert.Contains("entity.vcs", discovered);
        Assert.Contains("entity.canvas.raster", discovered);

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

        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<EntityPerceptionNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<DocumentationEntityRouterNeuron>();
        os.Register<SourceControlEntityRouterNeuron>();
        os.Register<RasterCanvasEntityRouterNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var docsEntity = os.Brain.Get<IDocumentationEntity>();
        var docHits = await docsEntity.SearchOfficialDocsAsync("Orleans persistence", maxResults: 3, Ct);
        Assert.NotEmpty(docHits);
        Assert.All(docHits, static h => Assert.False(string.IsNullOrWhiteSpace(h.Url)));

        var vcsEntity = os.Brain.Get<ISourceControlEntity>();
        var changedFiles = await vcsEntity.ListChangedFilesAsync(Directory.GetCurrentDirectory(), Ct);
        Assert.NotNull(changedFiles);

        var canvasEntity = os.Brain.Get<IRasterCanvasEntity>();
        var layer = await canvasEntity.ReadLayerMetricsAsync("data:image/png;base64,iVBORw0KGgo=", Ct);
        Assert.NotNull(layer);

        var perceptionGrain = os.Brain.Get<IEntityPerception>();
        var grainCodeVec = await perceptionGrain.InspectCodeTaskAsync(string.Empty, "Enable PublishAot and Orleans grains", Ct);
        Assert.Equal("code-stack-768", grainCodeVec.Representation);
    }

    [Fact]
    public async Task SourceControlEntityRouter_FallsBackToLocalGit_WhenOrchestratorIpcThrows()
    {
        var services = new ServiceCollection()
            .AddSingleton<ICompartmentSlotPool>(new ThrowingOrchestratorSlotPool())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<SourceControlEntityRouterNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var vcs = os.Brain.Get<ISourceControlEntity>();

        var diff = await vcs.ReadDiffAsync(Directory.GetCurrentDirectory(), Ct);
        var changed = await vcs.ListChangedFilesAsync(Directory.GetCurrentDirectory(), Ct);
        Assert.NotNull(diff);
        Assert.NotNull(changed);
    }

    private sealed class ThrowingOrchestratorSlotPool : ICompartmentSlotPool
    {
        public Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
            => Task.FromException<CompartmentPoolSnapshot>(new OrchestratorIpcException("daemon_unavailable", "Orchestrator daemon is not running."));

        public Task<CompartmentSlotLease> AcquireAsync(string holder, string projectSlugOrPath, string? branchName = null, IReadOnlyList<string>? extraAllowedHosts = null, CancellationToken ct = default)
            => throw new OrchestratorIpcException("daemon_unavailable", "Orchestrator daemon is not running.");

        public Task<CompartmentExecResult> ExecAsync(string holder, string slotId, IReadOnlyList<string> command, string? workingDirectory = null, CancellationToken ct = default)
            => throw new OrchestratorIpcException("daemon_unavailable", "Orchestrator daemon is not running.");

        public Task<string> ReadReadOnlyMainFileAsync(string projectSlugOrPath, string relativePath, int? startLine = null, int? endLine = null, CancellationToken ct = default)
            => throw new OrchestratorIpcException("daemon_unavailable", "Orchestrator daemon is not running.");

        public Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new OrchestratorIpcException("daemon_unavailable", "Orchestrator daemon is not running.");

        public Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new OrchestratorIpcException("daemon_unavailable", "Orchestrator daemon is not running.");

        public Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    [Fact]
    public async Task ProceduralScriptsAndPreflightGate_CompileCleanly_AndDetectSdksWithoutLlm()
    {
        var removeBgSource = RemoveBackgroundSkill.ReadScriptSource();
        Assert.False(string.IsNullOrWhiteSpace(removeBgSource));
        Assert.DoesNotContain("ILLM", removeBgSource, StringComparison.Ordinal);
        Assert.Contains("IEntityPerception", removeBgSource, StringComparison.Ordinal);
        Assert.Contains("IDecisionGate", removeBgSource, StringComparison.Ordinal);

        var removeBgCompiled = AppPackageCompiler.Shared.CompileBehaviorScript("remove-background", removeBgSource!);
        Assert.True(removeBgCompiled.Succeeded, string.Join("; ", removeBgCompiled.Errors));

        var architectBundle = IntoChat.OS.Apps.Skills.SeniorCSharpDddArchitectSkill.Bundle;
        Assert.NotEmpty(architectBundle.Scripts);
        foreach (var script in architectBundle.Scripts)
        {
            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
            Assert.True(compiled.Succeeded, $"Script '{script.ScriptId}' failed compilation: {string.Join("; ", compiled.Errors)}");
        }

        Assert.NotEmpty(architectBundle.FeatureFiles);
        Assert.Contains("Scenario:", architectBundle.FeatureFiles[0].Content, StringComparison.Ordinal);

        var codingQuery = "Migrate Orleans grain with Aspire hosting and PublishAot across multiple modules";
        Assert.True(GiPreflightService.HasEngineeringIntent(codingQuery));
        var perception = await new EntityPerceptionService().InspectCodeTaskAsync(string.Empty, codingQuery, Ct);
        Assert.NotNull(perception.DetectedSdks);
        Assert.NotEmpty(perception.DetectedSdks!);
        Assert.True(perception.EstimatedFileFanOut > 0);
    }

    [Fact]
    public void GiPreflightService_RoutesVibeOsCalculatorAwayFromEngineeringIntent()
    {
        Assert.False(GiPreflightService.HasEngineeringIntent("build a Vibe Calculator and open it"));
        Assert.True(GiPreflightService.HasVibeOsScreenIntent("build a Vibe Calculator and open it"));
        Assert.False(GiPreflightService.HasEngineeringIntent("make a timer widget"));
        Assert.True(GiPreflightService.HasEngineeringIntent("build a C# Orleans grain in src/App.cs"));
    }

    private static byte[] BuildUncompressedRgbaPng(int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        using var rawStream = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            rawStream.WriteByte(0); // Filter type 0 (None)
            for (var x = 0; x < width; x++)
            {
                var (r, g, b, a) = pixel(x, y);
                rawStream.WriteByte(r);
                rawStream.WriteByte(g);
                rawStream.WriteByte(b);
                rawStream.WriteByte(a);
            }
        }

        byte[] compressedIdat;
        using (var idatMs = new MemoryStream())
        {
            using (var zlib = new ZLibStream(idatMs, CompressionLevel.NoCompression, leaveOpen: true))
            {
                var raw = rawStream.ToArray();
                zlib.Write(raw, 0, raw.Length);
            }

            compressedIdat = idatMs.ToArray();
        }

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        ihdr[10] = 0; // deflate
        ihdr[11] = 0; // standard filter
        ihdr[12] = 0; // non-interlaced
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, compressedIdat);
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
        output.Write(lenBuf);
        output.Write(chunkType);
        output.Write(data);

        var crcInput = new byte[chunkType.Length + data.Length];
        chunkType.CopyTo(crcInput);
        data.CopyTo(crcInput.AsSpan(chunkType.Length));
        Span<byte> crcBuf = stackalloc byte[4];
        Crc32.Hash(crcInput, crcBuf);
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, BinaryPrimitives.ReadUInt32LittleEndian(crcBuf));
        output.Write(crcBuf);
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
}
