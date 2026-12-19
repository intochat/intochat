namespace IntoChat.OS.Release.Distribution;

public static class OsBundleStage
{
    private static readonly string[] CompanionRuntimeBinaryNames = ["pin-vault", "pin-vault-gui", "ci-runners", "wg-socks"];

    public static string[] AssertInputs(string repoRoot, ClientPlatform platform, bool skipFlutter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var inputs = new List<string>();
        var uiDir = Path.Combine(repoRoot, "ui");

        if (platform.IsDesktop()) { AddDesktopInputs(repoRoot, uiDir, platform, skipFlutter, inputs); }
        else if (platform == ClientPlatform.Android) { inputs.AddRange([Path.Combine(uiDir, "pubspec.yaml"), Path.Combine(uiDir, "android", "app", "build.gradle.kts")]); }
        else if (platform == ClientPlatform.Ios) { inputs.AddRange([Path.Combine(uiDir, "pubspec.yaml"), Path.Combine(uiDir, "ios", "Runner.xcodeproj", "project.pbxproj")]); }
        else if (platform.IsSovereignOs()) { AddSovereignInputs(repoRoot, uiDir, skipFlutter, inputs); }

        var missing = inputs.Where(static path => !File.Exists(path)).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException($"Required packaging inputs not found: {string.Join(", ", missing)}");
        }

        return [.. inputs];
    }

    public static async Task<OsBundleLayout> StageAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Platform.IsDesktop())
        {
            throw new InvalidOperationException($"'{options.Platform.ToToken()}' is a mobile Flutter client and does not stage a desktop OS bundle.");
        }

        _ = AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter);
        var rid = options.Platform.ToToken();
        var bundleRoot = options.ResolveBundleDir();
        if (Directory.Exists(bundleRoot)) { Directory.Delete(bundleRoot, recursive: true); }

        var layout = PrepareLayoutSkeleton(bundleRoot, options.Platform, options.RepoRoot);
        if (options.Platform.IsMacOsDesktop() && !options.SkipFlutter)
        {
            await BuildFlutterDesktopShellAsync(Path.Combine(options.RepoRoot, "ui"), layout, options.Platform, cancellationToken).ConfigureAwait(false);
        }

        await PublishKernelAndSandboxAsync(options, rid, layout, cancellationToken).ConfigureAwait(false);
        if (!options.Platform.IsMacOsDesktop() && !options.SkipFlutter)
        {
            await BuildFlutterDesktopShellAsync(Path.Combine(options.RepoRoot, "ui"), layout, options.Platform, cancellationToken).ConfigureAwait(false);
        }

        await StageCompanionsIfEnabledAsync(options.RepoRoot, rid, cancellationToken).ConfigureAwait(false);
        StageCompanionRuntimeBinariesIfPresent(options.RepoRoot, rid, layout);
        await OsBundleLaunchers.EnsureRootLaunchersAndMainExecutableAsync(layout, cancellationToken).ConfigureAwait(false);
        return layout;
    }

    public static OsBundleLayout PrepareLayoutSkeleton(string bundleRoot, ClientPlatform platform, string? repoRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundleRoot);
        if (!platform.IsDesktop()) { throw new ArgumentException($"Platform '{platform}' is not a desktop bundle target.", nameof(platform)); }

        var layout = new OsBundleLayout(bundleRoot, platform);
        Directory.CreateDirectory(layout.RootDir);
        if (layout.IsMacAppBundle) { PrepareMacAppBundleDirs(layout, repoRoot); }
        else { Directory.CreateDirectory(layout.ShellDir); }

        Directory.CreateDirectory(layout.KernelDir);
        Directory.CreateDirectory(layout.UnitHostDir);
        Directory.CreateDirectory(layout.RuntimeBinDir);
        Directory.CreateDirectory(layout.CliDir);
        return layout;
    }

    public static Task EnsureRootLaunchersAndMainExecutableAsync(OsBundleLayout layout, CancellationToken cancellationToken = default)
        => OsBundleLaunchers.EnsureRootLaunchersAndMainExecutableAsync(layout, cancellationToken);

    public static void StageCompanionRuntimeBinariesIfPresent(string repoRoot, string rid, OsBundleLayout layout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(rid);
        ArgumentNullException.ThrowIfNull(layout);

        Directory.CreateDirectory(layout.RuntimeBinDir);
        var isWindows = layout.Platform.IsWindowsDesktop();
        string[] candidateDirs = [Path.Combine(repoRoot, "artifacts", "runtime-bin", rid), Path.Combine(repoRoot, "eng", "runtime", rid, "bin"), Path.Combine(repoRoot, "tools", "bin", rid)];
        foreach (var baseName in CompanionRuntimeBinaryNames) { StageSingleCompanionBinaryIfPresent(baseName, isWindows, candidateDirs, layout.RuntimeBinDir); }

        foreach (var dir in candidateDirs)
        {
            var devContainersSrc = Path.Combine(dir, "devcontainers");
            if (Directory.Exists(devContainersSrc))
            {
                CompanionArchiveExtractor.CopyDirectoryManaged(devContainersSrc, Path.Combine(layout.RuntimeBinDir, "devcontainers"));
                break;
            }
        }
    }

    private static void AddDesktopInputs(string repoRoot, string uiDir, ClientPlatform platform, bool skipFlutter, List<string> inputs)
    {
        inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj"));
        inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Sandbox", "IntoChat.OS.Sandbox.csproj"));
        if (platform.IsWindowsDesktop()) { inputs.Add(Path.Combine(repoRoot, "eng", "release", "winget", "IntoChat.OS.yaml")); }
        else if (platform.IsMacOsDesktop() && File.Exists(Path.Combine(repoRoot, "eng", "release", "homebrew", "intochat.rb")))
        {
            inputs.Add(Path.Combine(repoRoot, "eng", "release", "homebrew", "intochat.rb"));
        }

        if (skipFlutter) { return; }
        inputs.Add(Path.Combine(uiDir, "pubspec.yaml"));
        inputs.Add(platform switch
        {
            _ when platform.IsWindowsDesktop() => Path.Combine(uiDir, "windows", "CMakeLists.txt"),
            _ when platform.IsLinuxDesktop() => Path.Combine(uiDir, "linux", "CMakeLists.txt"),
            _ => Path.Combine(uiDir, "macos", "Runner.xcodeproj", "project.pbxproj"),
        });
    }

    private static void AddSovereignInputs(string repoRoot, string uiDir, bool skipFlutter, List<string> inputs)
    {
        inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj"));
        inputs.Add(Path.Combine(repoRoot, "src", "IntoChat.OS.Sandbox", "IntoChat.OS.Sandbox.csproj"));
        if (!skipFlutter) { inputs.AddRange([Path.Combine(uiDir, "pubspec.yaml"), Path.Combine(uiDir, "drm", "CMakeLists.txt")]); }
    }

    private static async Task PublishKernelAndSandboxAsync(DistributionOptions options, string rid, OsBundleLayout layout, CancellationToken ct)
    {
        Directory.CreateDirectory(layout.KernelDir);
        Directory.CreateDirectory(layout.UnitHostDir);
        Directory.CreateDirectory(layout.RuntimeBinDir);
        Directory.CreateDirectory(layout.CliDir);

        var kernelProj = Path.Combine(options.RepoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj");
        var sandboxProj = Path.Combine(options.RepoRoot, "src", "IntoChat.OS.Sandbox", "IntoChat.OS.Sandbox.csproj");
        await PublishDotnetAsync(kernelProj, options.Configuration, rid, layout.KernelDir, options.RepoRoot, ct).ConfigureAwait(false);
        CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(layout.KernelDir, options.Platform.KernelExecutableName()));
        await PublishDotnetAsync(sandboxProj, options.Configuration, rid, layout.UnitHostDir, options.RepoRoot, ct).ConfigureAwait(false);
        await OsBundleLaunchers.StageUnitHostShimAsync(layout, ct).ConfigureAwait(false);
    }

    private static async Task StageCompanionsIfEnabledAsync(string repoRoot, string rid, CancellationToken ct)
    {
        var skip = Environment.GetEnvironmentVariable(CompanionToolchainBootstrap.DisableAutoBootstrapEnvVar);
        if (CompanionToolchainBootstrap.AreRequiredCompanionsStaged(repoRoot, rid)
            || string.Equals(skip, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(skip, "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            _ = await CompanionToolchainBootstrap.EnsureStagedForRidAsync(repoRoot, rid, Console.Out, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            await Console.Out.WriteLineAsync($"[stage-os] Companion download skipped ({ex.Message}); proceeding with available local runtime binaries.".AsMemory(), ct).ConfigureAwait(false);
        }
    }

    private static void PrepareMacAppBundleDirs(OsBundleLayout layout, string? repoRoot)
    {
        Directory.CreateDirectory(layout.MacOsExecutablesDir);
        Directory.CreateDirectory(Path.Combine(layout.MacContentsDir, "Frameworks"));
        Directory.CreateDirectory(layout.MacResourcesDir);
        if (string.IsNullOrWhiteSpace(repoRoot)) { return; }

        var infoPlist = Path.Combine(repoRoot, "ui", "macos", "Runner", "Info.plist");
        var targetPlist = Path.Combine(layout.MacContentsDir, "Info.plist");
        if (File.Exists(infoPlist) && !File.Exists(targetPlist)) { File.Copy(infoPlist, targetPlist, overwrite: true); }
    }

    private static void StageSingleCompanionBinaryIfPresent(string baseName, bool isWindows, ReadOnlySpan<string> candidateDirs, string runtimeBinDir)
    {
        string[] fileNames = isWindows ? [$"{baseName}.exe", $"{baseName}.cmd"] : [baseName];
        foreach (var fileName in fileNames)
        {
            foreach (var dir in candidateDirs)
            {
                var source = Path.Combine(dir, fileName);
                if (!File.Exists(source)) { continue; }
                var dest = Path.Combine(runtimeBinDir, fileName);
                File.Copy(source, dest, overwrite: true);
                if (!isWindows) { CompanionArchiveExtractor.SetExecutableIfPosix(dest); }
                return;
            }
        }
    }

    private static Task PublishDotnetAsync(string project, string configuration, string rid, string outputDir, string repoRoot, CancellationToken ct)
        => CompanionArchiveExtractor.RunCheckedAsync("dotnet", ["publish", project, "-c", configuration, "-r", rid, "-o", outputDir, "-p:CodeGraphRefresh=false", "-p:DebugType=none", "--nologo", "--self-contained", "-p:PublishReadyToRun=true"], repoRoot, ct);

    private static async Task BuildFlutterDesktopShellAsync(string uiDir, OsBundleLayout layout, ClientPlatform platform, CancellationToken ct)
    {
        var toolchain = new FlutterToolchain(uiDir);
        if (platform.IsWindowsDesktop())
        {
            CompanionArchiveExtractor.CopyDirectoryPreservingLinks(await toolchain.BuildWindowsDesktopAsync(true, ct).ConfigureAwait(false), layout.ShellDir);
        }
        else if (platform.IsLinuxDesktop())
        {
            CompanionArchiveExtractor.CopyDirectoryPreservingLinks(await toolchain.BuildLinuxDesktopAsync(true, ct).ConfigureAwait(false), layout.ShellDir);
            CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(layout.ShellDir, ClientPlatformTargets.FlutterDesktopBinaryBaseName));
        }
        else if (platform.IsMacOsDesktop())
        {
            CompanionArchiveExtractor.CopyDirectoryPreservingLinks(await toolchain.BuildMacOsDesktopAsync(true, ct).ConfigureAwait(false), layout.MacAppBundleDir);
            CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(layout.MacOsExecutablesDir, ClientPlatformTargets.FlutterDesktopBinaryBaseName));
        }
    }
}
