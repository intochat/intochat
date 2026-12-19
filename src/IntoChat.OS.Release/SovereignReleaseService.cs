using System.Globalization;
using IntoChat.OS.Contracts.Release;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Virtualization;

namespace IntoChat.OS.Release;

public sealed class SovereignReleaseService(TimeProvider? timeProvider = null) : ISovereignRelease
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public Task<string[]> AssertPackagingInputsAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(OsBundleStage.AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter));
    }

    public Task<OsBundleLayout> StageOsBundleAsync(DistributionOptions options, CancellationToken cancellationToken = default)
        => OsBundleStage.StageAsync(options, cancellationToken);

    public Task PackDesktopAsync(DistributionOptions options, CancellationToken cancellationToken = default)
        => ClientDistributionPackager.PackDesktopAsync(options, cancellationToken);

    public Task PackMobileAsync(DistributionOptions options, CancellationToken cancellationToken = default)
        => ClientDistributionPackager.PackMobileAsync(options, cancellationToken);

    public Task<PackagedSovereignOsArtifacts> PackageOsAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        var arch = options.Platform == ClientPlatform.SovereignArm64 ? "arm64" : "x86_64";
        var artifacts = SovereignOsImagePackager.PackageDeterministicOsRelease(
            options.RepoRoot,
            options.ResolveOutputDir(),
            architecture: arch,
            version: options.Stamp.Version,
            profile: options.Profile ?? SovereignOsImagePackager.DefaultProfile);
        WriteReleaseManifestIfRequested(options);
        return Task.FromResult(artifacts);
    }

    public Task<PackageOsResult> PackageOsAsync(string repoRoot, string outputDir, string architecture, string version, string profile = SovereignOsImagePackager.DefaultProfile, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var artifacts = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, outputDir, architecture, version, profile: profile);
        return Task.FromResult(new PackageOsResult(artifacts, architecture, version, profile));
    }

    public Task<QemuVmSpec> PrepareBootVmAsync(string repoRoot, SovereignBootMode mode, string architecture, string? gpuPassthroughBdf, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        cancellationToken.ThrowIfCancellationRequested();
        var arch = NormalizeArchitecture(architecture);
        var outDir = Path.Combine(repoRoot, "artifacts", "release");
        var isoPath = Path.Combine(outDir, $"intochat-os-{arch}.iso");
        if (!File.Exists(isoPath))
        {
            _ = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, outDir, arch, "1.0.0");
        }

        return Task.FromResult(new QemuVmSpec(
            isoPath,
            null,
            DefaultOvmfCodePath(arch),
            Path.Combine(outDir, $"UEFI_VARS.{arch}.enrolled.fd"),
            Path.Combine(outDir, "swtpm"),
            Headless: false,
            BootMode: mode,
            VfioGpuPassthroughBdf: gpuPassthroughBdf,
            Architecture: arch));
    }

    public IReadOnlyList<string> PreviewBootVmArguments(QemuVmSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var qemuBin = QemuMotherboardRunner.ResolveQemuBinary(spec.Architecture);
        var qemuArgs = QemuMotherboardRunner.BuildQemuArguments(spec, Path.Combine(spec.SwtpmStateDirectory, "swtpm.sock"));
        return [qemuBin, .. qemuArgs];
    }

    public async Task<int> PublishPortableUsbAsync(string usbDriveRoot, string repositoryRoot, CancellationToken cancellationToken = default)
    {
        var osDir = Path.Combine(usbDriveRoot, "bin", "os");
        Directory.CreateDirectory(osDir);
        var request = new HostProcessRequest("dotnet", [
            "publish",
            Path.Combine(repositoryRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj"),
            "-c", "Release",
            "-r", "win-x64",
            "-p:IntoChatOSAot=true",
            "-o", osDir,
        ])
        { WorkingDirectory = repositoryRoot, InheritConsole = true, CreateNoWindow = false };
        var result = await HostProcess.RunAsync(request, cancellationToken).ConfigureAwait(false);
        return result.ExitCode;
    }

    public static string NormalizeArchitecture(string architecture)
        => architecture.Contains("arm64", StringComparison.OrdinalIgnoreCase)
            || architecture.Contains("aarch64", StringComparison.OrdinalIgnoreCase)
            ? "arm64"
            : "x86_64";

    public static string DefaultOvmfCodePath(string architecture)
        => NormalizeArchitecture(architecture) == "arm64"
            ? "/usr/share/AAVMF/AAVMF_CODE.secboot.fd"
            : "/usr/share/OVMF/OVMF_CODE_4M.secboot.fd";

    private void WriteReleaseManifestIfRequested(DistributionOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.OsImage)
            || string.IsNullOrWhiteSpace(options.SandboxImage)
            || string.IsNullOrWhiteSpace(options.DevBoxImage))
        {
            return;
        }

        var manifest = new ReleaseManifest(
            Version: options.Stamp.Version,
            OsImage: options.OsImage.Trim(),
            SandboxImage: options.SandboxImage.Trim(),
            DevBoxImage: options.DevBoxImage.Trim(),
            Commit: options.Commit,
            DevSlotImage: options.DevSlotImage ?? options.DevBoxImage.Trim(),
            Channel: options.Stamp.Channel,
            ProducedAt: _timeProvider.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
        File.WriteAllText(options.ResolveReleaseManifestPath(), manifest.ToJson() + Environment.NewLine);
    }
}
