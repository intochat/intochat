namespace IntoChat.Release.Distribution;

public static class OsBundleStage
{
    private static readonly string[] CompanionRuntimeBinaryNames =
        ["pin-vault", "pin-vault-gui", "ci-runners", "wg-socks", "llama-server", "pgrust", "postgres", "initdb"];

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
            await BuildFlutterDesktopShellAsync(Path.Combine(options.RepoRoot, "ui"), layout, options, cancellationToken).ConfigureAwait(false);
        }

        await PublishKernelAndSandboxAsync(options, rid, layout, cancellationToken).ConfigureAwait(false);
        if (!options.Platform.IsMacOsDesktop() && !options.SkipFlutter)
        {
            await BuildFlutterDesktopShellAsync(Path.Combine(options.RepoRoot, "ui"), layout, options, cancellationToken).ConfigureAwait(false);
        }

        StageCompanionRuntimeBinariesIfPresent(options.RepoRoot, rid, layout);
        _ = MsixDistributionPackager.StageWave0PerceptionManifest(layout);
        await OsBundleLaunchers.EnsureRootLaunchersAndMainExecutableAsync(layout, cancellationToken).ConfigureAwait(false);
        if (options.StrictBundle)
        {
            MsixDistributionPackager.AssertStrictRuntimeBinaries(layout);
        }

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
        StageNativeLibrariesIfPresent(repoRoot, rid, layout);
        StagePostgresRuntimeIfPresent(repoRoot, rid, layout);
    }

    private static void StagePostgresRuntimeIfPresent(string repoRoot, string rid, OsBundleLayout layout)
    {
        var sourceDir = Path.Combine(repoRoot, "artifacts", "runtime-bin", rid, "postgres");
        if (!Directory.Exists(sourceDir))
        {
            return;
        }

        var runtimeDir = Path.GetDirectoryName(layout.RuntimeBinDir) ?? layout.RootDir;
        var targetDir = Path.Combine(runtimeDir, "postgres");
        CompanionArchiveExtractor.CopyDirectoryPreservingLinks(sourceDir, targetDir);
        if (!layout.Platform.IsWindowsDesktop())
        {
            CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(targetDir, "bin", "postgres"));
            CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(targetDir, "bin", "initdb"));
        }
    }

    private static void StageNativeLibrariesIfPresent(string repoRoot, string rid, OsBundleLayout layout)
    {
        var libFileName = ResolveNativeLibraryFileName(layout.Platform, "intochat_net");
        string[] candidateDirs =
        [
            Path.Combine(repoRoot, "native", "intochat_net", "target", "release"),
            Path.Combine(repoRoot, "artifacts", "runtime-bin", rid),
            Path.Combine(repoRoot, "eng", "runtime", rid, "bin"),
        ];

        foreach (var dir in candidateDirs)
        {
            var source = Path.Combine(dir, libFileName);
            if (!File.Exists(source)) { continue; }
            var dest = Path.Combine(layout.RuntimeBinDir, libFileName);
            File.Copy(source, dest, overwrite: true);
            return;
        }
    }

    internal static string ResolveNativeLibraryFileName(ClientPlatform platform, string baseName)
        => platform.IsWindowsDesktop()
            ? $"{baseName}.dll"
            : platform.IsMacOsDesktop()
                ? $"lib{baseName}.dylib"
                : $"lib{baseName}.so";

    private static void AddDesktopInputs(string repoRoot, string uiDir, ClientPlatform platform, bool skipFlutter, List<string> inputs)
    {
        inputs.Add(Path.Combine(repoRoot, "os", "IntoChat.Kernel", "IntoChat.Kernel.csproj"));
        inputs.Add(Path.Combine(repoRoot, "os", "IntoChat.OS", "IntoChat.OS.csproj"));
        if (platform.IsWindowsDesktop()) { inputs.Add(Path.Combine(repoRoot, "eng", "release", "winget", "IntoChat.yaml")); }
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
        inputs.Add(Path.Combine(repoRoot, "os", "IntoChat.Kernel", "IntoChat.Kernel.csproj"));
        inputs.Add(Path.Combine(repoRoot, "os", "IntoChat.OS", "IntoChat.OS.csproj"));
        if (!skipFlutter) { inputs.AddRange([Path.Combine(uiDir, "pubspec.yaml"), Path.Combine(uiDir, "drm", "CMakeLists.txt")]); }
    }

    private static async Task PublishKernelAndSandboxAsync(DistributionOptions options, string rid, OsBundleLayout layout, CancellationToken ct)
    {
        Directory.CreateDirectory(layout.KernelDir);
        Directory.CreateDirectory(layout.UnitHostDir);
        Directory.CreateDirectory(layout.RuntimeBinDir);
        Directory.CreateDirectory(layout.CliDir);

        var osProj = Path.Combine(options.RepoRoot, "os", "IntoChat.OS", "IntoChat.OS.csproj");
        var kernelProj = Path.Combine(options.RepoRoot, "os", "IntoChat.Kernel", "IntoChat.Kernel.csproj");
        var sandboxProj = Path.Combine(options.RepoRoot, "os", "IntoChat.Sandbox", "IntoChat.Sandbox.csproj");
        var version = options.Stamp.Version;

        var osOutDir = layout.IsMacAppBundle ? layout.MacOsExecutablesDir : layout.RootDir;
        await PublishDotnetAsync(osProj, options.Configuration, rid, osOutDir, options.RepoRoot, version, ct, winGui: options.Platform.IsWindowsDesktop()).ConfigureAwait(false);
        SetExecutableIfPosix(Path.Combine(osOutDir, options.Platform.OsLauncherExecutableName()));
        if (layout.IsMacAppBundle)
        {
            PatchMacInfoPlistExecutable(Path.Combine(layout.MacContentsDir, "Info.plist"), options.Platform.OsLauncherExecutableName());
        }

        await PublishDotnetAsync(kernelProj, options.Configuration, rid, layout.KernelDir, options.RepoRoot, version, ct).ConfigureAwait(false);
        SetExecutableIfPosix(Path.Combine(layout.KernelDir, options.Platform.KernelExecutableName()));

        await PublishDotnetAsync(sandboxProj, options.Configuration, rid, layout.UnitHostDir, options.RepoRoot, version, ct).ConfigureAwait(false);
        SetExecutableIfPosix(Path.Combine(layout.UnitHostDir, options.Platform.IsWindowsDesktop() ? "IntoChat.Sandbox.exe" : "IntoChat.Sandbox"));
    }

    private static void SetExecutableIfPosix(string path)
    {
        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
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

    public static void PatchMacInfoPlistExecutable(string infoPlistPath, string executableName)
    {
        if (string.IsNullOrWhiteSpace(infoPlistPath) || !File.Exists(infoPlistPath) || string.IsNullOrWhiteSpace(executableName))
        {
            return;
        }

        var content = File.ReadAllText(infoPlistPath);
        const string key = "<key>CFBundleExecutable</key>";
        var keyIndex = content.IndexOf(key, StringComparison.Ordinal);
        if (keyIndex < 0)
        {
            return;
        }

        var openTag = content.IndexOf("<string>", keyIndex + key.Length, StringComparison.Ordinal);
        var closeTag = openTag >= 0 ? content.IndexOf("</string>", openTag + "<string>".Length, StringComparison.Ordinal) : -1;
        if (openTag < 0 || closeTag < 0)
        {
            return;
        }

        var updated = string.Concat(
            content.AsSpan(0, openTag + "<string>".Length),
            executableName,
            content.AsSpan(closeTag));
        File.WriteAllText(infoPlistPath, updated);
    }

    private static Task PublishDotnetAsync(string project, string configuration, string rid, string outputDir, string repoRoot, string version, CancellationToken ct, bool winGui = false)
    {
        List<string> args = ["publish", project, "-c", configuration, "-r", rid, "-o", outputDir, "-p:DebugType=none", $"-p:IntoChatOSVersion={version}", "-p:IntoChatOSProductionOnly=true", "--nologo", "--self-contained", "-p:PublishReadyToRun=true"];
        if (winGui)
        {
            args.Add("-p:IntoChatOSWinGui=true");
        }

        return CompanionArchiveExtractor.RunCheckedAsync("dotnet", args, repoRoot, ct);
    }

    private static async Task BuildFlutterDesktopShellAsync(string uiDir, OsBundleLayout layout, DistributionOptions options, CancellationToken ct)
    {
        var platform = options.Platform;
        var toolchain = new FlutterToolchain(uiDir, options.Stamp.Version);
        if (platform.IsWindowsDesktop())
        {
            CompanionArchiveExtractor.CopyDirectoryPreservingLinks(await toolchain.BuildWindowsDesktopAsync(true, ct).ConfigureAwait(false), layout.ShellDir);
        }
        else if (platform.IsLinuxDesktop())
        {
            CompanionArchiveExtractor.CopyDirectoryPreservingLinks(await toolchain.BuildLinuxDesktopAsync(true, ct, platform).ConfigureAwait(false), layout.ShellDir);
            CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(layout.ShellDir, ClientPlatformTargets.FlutterDesktopBinaryBaseName));
            var linuxIconSrc = Path.Combine(uiDir, "web", "icons", "Icon-512.png");
            if (File.Exists(linuxIconSrc))
            {
                File.Copy(linuxIconSrc, Path.Combine(layout.ShellDir, "intochat.png"), overwrite: true);
                File.Copy(linuxIconSrc, Path.Combine(layout.RootDir, "intochat.png"), overwrite: true);
            }
        }
        else if (platform.IsMacOsDesktop())
        {
            CompanionArchiveExtractor.CopyDirectoryPreservingLinks(await toolchain.BuildMacOsDesktopAsync(true, ct).ConfigureAwait(false), layout.MacAppBundleDir);
            CompanionArchiveExtractor.SetExecutableIfPosix(Path.Combine(layout.MacOsExecutablesDir, ClientPlatformTargets.FlutterDesktopBinaryBaseName));
        }
    }
}
