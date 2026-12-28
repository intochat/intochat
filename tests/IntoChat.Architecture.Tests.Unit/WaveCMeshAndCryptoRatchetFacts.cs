using Xunit;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class WaveCMeshAndCryptoRatchetFacts
{
    private static string RepoRoot => FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate IntoChat.slnx from AppContext.BaseDirectory.");
    }

    [Fact]
    public void IntoChatNetCrate_UsesIrohBlobsAndOpenMlsWithPermissiveLicenseConfig()
    {
        var crateDir = Path.Combine(RepoRoot, "native", "intochat_net");
        var cargoPath = Path.Combine(crateDir, "Cargo.toml");
        var denyPath = Path.Combine(crateDir, "deny.toml");
        var headerPath = Path.Combine(crateDir, "include", "intochat_net.h");

        Assert.True(File.Exists(cargoPath), $"Expected Cargo.toml at {cargoPath}");
        Assert.True(File.Exists(denyPath), $"Expected deny.toml at {denyPath}");
        Assert.True(File.Exists(headerPath), $"Expected C header at {headerPath}");

        var cargo = File.ReadAllText(cargoPath);
        Assert.Contains("iroh =", cargo, StringComparison.Ordinal);
        Assert.Contains("iroh-blobs =", cargo, StringComparison.Ordinal);
        Assert.Contains("openmls =", cargo, StringComparison.Ordinal);
        Assert.Contains("MIT OR Apache-2.0", cargo, StringComparison.Ordinal);

        var deny = File.ReadAllText(denyPath);
        Assert.DoesNotContain("GPL", deny, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AGPL", deny, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MeshSoftware_UsesSourceGeneratedLibraryImportAnd4TierFallback()
    {
        var transportDir = Path.Combine(RepoRoot, "software", "intochat", "mesh", "Runtime", "Mesh", "Transport");
        var interopPath = Path.Combine(transportDir, "IntoChatNetInterop.cs");
        var irohTransportPath = Path.Combine(transportDir, "IrohMeshTransport.cs");

        Assert.True(File.Exists(interopPath));
        Assert.True(File.Exists(irohTransportPath));

        var interop = File.ReadAllText(interopPath);
        Assert.Contains("[LibraryImport(", interop, StringComparison.Ordinal);
        Assert.DoesNotContain("[DllImport(", interop, StringComparison.Ordinal);

        var transport = File.ReadAllText(irohTransportPath);
        Assert.Contains("MeshConnectionPath", transport, StringComparison.Ordinal);
        Assert.Contains("MeshQuicRttMs", transport, StringComparison.Ordinal);
        Assert.Contains("MeshRelayFallbackCount", transport, StringComparison.Ordinal);
    }

    [Fact]
    public void FlutterUi_ProvidesConditionalDartFfiBridge()
    {
        var transportDir = Path.Combine(RepoRoot, "ui", "lib", "runtime", "transport");
        Assert.True(File.Exists(Path.Combine(transportDir, "intochat_net_bridge.dart")));
        Assert.True(File.Exists(Path.Combine(transportDir, "intochat_net_bridge_stub.dart")));
        Assert.True(File.Exists(Path.Combine(transportDir, "intochat_net_bridge_ffi.dart")));
    }

    [Fact]
    public void Stage11_MeshSyncSplitsControlGrainAndBackgroundWorkerWithoutGrainSuffix()
    {
        var syncDir = Path.Combine(RepoRoot, "software", "intochat", "mesh", "Runtime", "Mesh", "Sync");
        var grainPath = Path.Combine(syncDir, "MeshSync.cs");
        var workerPath = Path.Combine(syncDir, "MeshSyncWorker.cs");
        var mlsServicePath = Path.Combine(RepoRoot, "software", "intochat", "mesh", "Runtime", "Mesh", "Mls", "MlsGroupService.cs");
        var blobSourcePath = Path.Combine(RepoRoot, "software", "intochat", "mesh", "Runtime", "Mesh", "Blobs", "IrohBlobPeerModelSource.cs");

        Assert.True(File.Exists(grainPath), $"Expected {grainPath}");
        Assert.True(File.Exists(workerPath), $"Expected {workerPath}");
        Assert.True(File.Exists(mlsServicePath), $"Expected {mlsServicePath}");
        Assert.True(File.Exists(blobSourcePath), $"Expected {blobSourcePath}");

        var grainSrc = File.ReadAllText(grainPath);
        Assert.Contains("class MeshSync(", grainSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("class MeshSyncGrain", grainSrc, StringComparison.Ordinal);
        Assert.Contains("IRemindable", grainSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfigureAwait(false)", grainSrc, StringComparison.Ordinal);

        var workerSrc = File.ReadAllText(workerPath);
        Assert.Contains("BackgroundService", workerSrc, StringComparison.Ordinal);
    }

    [Fact]
    public void Stage11_SpacesAndAssistantUsePureSdkSeamsWithoutPeerSoftwareReferences()
    {
        var spacesCsproj = File.ReadAllText(Path.Combine(RepoRoot, "software", "intochat", "spaces", "IntoChat.Software.Spaces.csproj"));
        var assistantCsproj = File.ReadAllText(Path.Combine(RepoRoot, "software", "intochat", "assistant", "IntoChat.Software.Assistant.csproj"));

        Assert.DoesNotContain("IntoChat.Software.Mesh", spacesCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("IntoChat.Software.Mesh", assistantCsproj, StringComparison.Ordinal);

        var spaceSrc = File.ReadAllText(Path.Combine(RepoRoot, "software", "intochat", "spaces", "Internal", "Space.cs"));
        Assert.Contains("IMlsGroupService", spaceSrc, StringComparison.Ordinal);
        Assert.Contains("SetRoomSafeAiConsentAsync", spaceSrc, StringComparison.Ordinal);

        var downloaderSrc = File.ReadAllText(Path.Combine(RepoRoot, "software", "intochat", "assistant", "Internal", "Provisioning", "ResumableCasDownloader.cs"));
        Assert.Contains("IPeerModelBlobSource", downloaderSrc, StringComparison.Ordinal);
    }

    [Fact]
    public void Stage12_CallsProvidesP2pWebRtcAndMlsSFrameWithoutPeerProjectReference()
    {
        var callsDir = Path.Combine(RepoRoot, "software", "intochat", "calls");
        var callsCsproj = File.ReadAllText(Path.Combine(callsDir, "IntoChat.Software.Calls.csproj"));
        Assert.DoesNotContain("IntoChat.Software.Mesh", callsCsproj, StringComparison.Ordinal);

        var transportsSrc = File.ReadAllText(Path.Combine(callsDir, "Internal", "CallsTransports.cs"));
        Assert.Contains("class P2pWebRtcCallTransport", transportsSrc, StringComparison.Ordinal);
        Assert.Contains("class MlsSFrameKeyProvider", transportsSrc, StringComparison.Ordinal);

        var telemetrySrc = File.ReadAllText(Path.Combine(RepoRoot, "sdk", "IntoChat", "Telemetry", "IntoChatTelemetry.cs"));
        Assert.Contains("intochat.calls.transport_mode", telemetrySrc, StringComparison.Ordinal);
        Assert.Contains("intochat.calls.sframe_key_rotations", telemetrySrc, StringComparison.Ordinal);
        Assert.Contains("intochat.mesh.devices_paired", telemetrySrc, StringComparison.Ordinal);
    }
}
