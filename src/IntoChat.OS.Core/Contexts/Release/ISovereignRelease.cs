using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Virtualization;

namespace IntoChat.OS.Release;

// The bounded release/provisioning service: infrastructure actuation callable by Aspire pipeline steps and
// resource commands, the intochat.cs launcher, CI and future @Ino skills. It owns packaging, QEMU/ISO gates and
// local setup; the AppHost only adapts to it. Implementation lives in IntoChat.OS.Core (Contexts/Release).
public interface ISovereignRelease
{
    Task<string[]> AssertPackagingInputsAsync(DistributionOptions options, CancellationToken cancellationToken = default);

    Task<OsBundleLayout> StageOsBundleAsync(DistributionOptions options, CancellationToken cancellationToken = default);

    Task PackDesktopAsync(DistributionOptions options, CancellationToken cancellationToken = default);

    Task PackMobileAsync(DistributionOptions options, CancellationToken cancellationToken = default);

    Task<PackagedSovereignOsArtifacts> PackageOsAsync(DistributionOptions options, CancellationToken cancellationToken = default);

    Task<PackageOsResult> PackageOsAsync(string repoRoot, string outputDir, string architecture, string version, string profile = SovereignOsImagePackager.DefaultProfile, CancellationToken cancellationToken = default);

    Task<SovereignBootAssertionReport> VerifyOsIsoGateAsync(string repoRoot, CancellationToken cancellationToken = default);

    Task<TwoVmNatMeshVerificationReport> VerifyMeshAsync(string repoRoot, CancellationToken cancellationToken = default);

    Task<QemuVmSpec> PrepareBootVmAsync(string repoRoot, SovereignBootMode mode, string architecture, string? gpuPassthroughBdf, CancellationToken cancellationToken = default);

    IReadOnlyList<string> PreviewBootVmArguments(QemuVmSpec spec);
}

public sealed record PackageOsResult(PackagedSovereignOsArtifacts Artifacts, string Architecture, string Version, string Profile);

public interface IDeviceProvisioner
{
    Task<string?> PrepareAndroidAsync(string? explicitDevice, int kernelPort, CancellationToken cancellationToken = default);

    Task<(string? Device, string Message)> ConnectAndroidWirelessAsync(string? explicitDevice, int kernelPort, CancellationToken cancellationToken = default);

    Task<string?> ResolveIosDeviceAsync(IntoChat.OS.Modules.Workspace.Release.IosDeviceCandidate? _, CancellationToken cancellationToken = default);
}
