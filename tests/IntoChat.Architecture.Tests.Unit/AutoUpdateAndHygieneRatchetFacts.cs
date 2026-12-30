using Xunit;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class AutoUpdateAndHygieneRatchetFacts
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
    public void IntoChatOs_InvokesVelopackAppBuildRunAtStartup()
    {
        var path = Path.Combine(RepoRoot, "os", "IntoChat.OS", "Program.cs");
        var source = File.ReadAllText(path);
        Assert.Contains("VelopackApp.Build()", source, StringComparison.Ordinal);
        Assert.Contains(".Run();", source, StringComparison.Ordinal);
        Assert.Contains("OnBeforeUninstallFastCallback", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleasePackaging_DeletesCollidingInnoAndStandaloneAppImageScripts()
    {
        Assert.False(File.Exists(Path.Combine(RepoRoot, "eng", "release", "inno", "IntoChatSetup.iss")));
        Assert.False(File.Exists(Path.Combine(RepoRoot, "eng", "release", "linux", "build-appimage.sh")));
    }

    [Fact]
    public void DirectoryPackagesProps_ContainsZeroUnusedOrleansAlphaPackages()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot, "Directory.Packages.props"));
        Assert.DoesNotContain("Microsoft.Orleans.Journaling", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Microsoft.Orleans.DurableJobs", source, StringComparison.Ordinal);
    }

    [Fact]
    public void CrossPlatformIconsAndTray_MeetPlatformContracts()
    {
        var winCpp = File.ReadAllText(Path.Combine(RepoRoot, "ui", "windows", "runner", "flutter_window.cpp"));
        Assert.Contains("TaskbarCreated", winCpp, StringComparison.Ordinal);
        Assert.Contains("NOTIFYICON_VERSION_4", winCpp, StringComparison.Ordinal);

        var winRc = File.ReadAllText(Path.Combine(RepoRoot, "ui", "windows", "runner", "Runner.rc"));
        Assert.Contains("\"IntoChat OS\"", winRc, StringComparison.Ordinal);

        var macPlist = File.ReadAllText(Path.Combine(RepoRoot, "ui", "macos", "Runner", "Info.plist"));
        Assert.Contains("<string>AppIcon</string>", macPlist, StringComparison.Ordinal);

        var macMenu = File.ReadAllText(Path.Combine(RepoRoot, "ui", "macos", "Runner", "MenuBarController.swift"));
        Assert.Contains("makeBrandTemplateIcon", macMenu, StringComparison.Ordinal);

        var linuxCc = File.ReadAllText(Path.Combine(RepoRoot, "ui", "linux", "runner", "my_application.cc"));
        Assert.Contains("gtk_window_set_default_icon_name", linuxCc, StringComparison.Ordinal);
        Assert.Contains("org.kde.StatusNotifierItem", linuxCc, StringComparison.Ordinal);

        var installSh = File.ReadAllText(Path.Combine(RepoRoot, "eng", "install", "install.sh"));
        Assert.Contains("Icon=intochat", installSh, StringComparison.Ordinal);

        Assert.True(File.Exists(Path.Combine(RepoRoot, "ui", "android", "app", "src", "main", "res", "mipmap-anydpi-v26", "ic_launcher.xml")));

        var icon512 = File.ReadAllBytes(Path.Combine(RepoRoot, "ui", "web", "icons", "Icon-512.png"));
        var mask512 = File.ReadAllBytes(Path.Combine(RepoRoot, "ui", "web", "icons", "Icon-maskable-512.png"));
        var nugetIcon = File.ReadAllBytes(Path.Combine(RepoRoot, "eng", "assets", "nuget", "icon.png"));
        Assert.False(icon512.AsSpan().SequenceEqual(mask512), "Web maskable icon must include safe-zone padding distinct from Icon-512.png.");
        Assert.True(icon512.AsSpan().SequenceEqual(nugetIcon), "NuGet icon must align with IC| Icon-512.png.");
    }

    [Fact]
    public void AotJsonConverters_UsesNet11GenericGetTypeInfoWithoutCasts()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot, "sdk", "IntoChat", "Contracts", "AotJsonConverters.cs"));
        Assert.DoesNotContain("GetTypeInfo(typeof(", source, StringComparison.Ordinal);
        Assert.Contains("options.GetTypeInfo<T>()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OsBundleStage_PublishesWithIntoChatOSProductionOnly()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot, "tools", "IntoChat.Release", "Distribution", "OsBundleStage.cs"));
        Assert.Contains("-p:IntoChatOSProductionOnly=true", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ChildProjects_DoNotDuplicateIntoChatGeneratorsAnalyzerReference()
    {
        var offenders = new List<string>();
        foreach (var csproj in Directory.EnumerateFiles(RepoRoot, "*.csproj", SearchOption.AllDirectories))
        {
            var fileName = Path.GetFileName(csproj);
            if (string.Equals(fileName, "IntoChat.Generators.csproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var content = File.ReadAllText(csproj);
            if (!content.Contains("IntoChat.Generators.csproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var rawLine in content.Split('\n'))
            {
                var line = rawLine.Trim();
                if (!line.Contains("IntoChat.Generators.csproj", StringComparison.OrdinalIgnoreCase)
                    || !line.Contains("<ProjectReference", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (line.Contains("OutputItemType=\"Analyzer\"", StringComparison.OrdinalIgnoreCase))
                {
                    offenders.Add($"{Path.GetRelativePath(RepoRoot, csproj)}: duplicate OutputItemType=\"Analyzer\" (already inherited from Directory.Build.props)");
                }
                else if (line.Contains("ReferenceOutputAssembly=\"true\"", StringComparison.OrdinalIgnoreCase)
                    && (!line.Contains("SetPlatform=\"Platform=AnyCPU\"", StringComparison.Ordinal)
                        || !line.Contains("GlobalPropertiesToRemove=\"PublishAot;RuntimeIdentifier;SelfContained\"", StringComparison.Ordinal)))
                {
                    offenders.Add($"{Path.GetRelativePath(RepoRoot, csproj)}: ReferenceOutputAssembly=\"true\" must match Directory.Build.props SetPlatform and GlobalPropertiesToRemove");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Duplicate or misaligned IntoChat.Generators.csproj ProjectReference found:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void ProjectAndPropsFiles_ContainZeroOrleansExp005Suppressions()
    {
        var offenders = new List<string>();
        foreach (var ext in new[] { "*.csproj", "*.props" })
        {
            foreach (var file in Directory.EnumerateFiles(RepoRoot, ext, SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}artifacts{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                    || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (File.ReadAllText(file).Contains("ORLEANSEXP005", StringComparison.Ordinal))
                {
                    offenders.Add(Path.GetRelativePath(RepoRoot, file));
                }
            }
        }

        Assert.True(offenders.Count == 0, "ORLEANSEXP005 suppression found in:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void DeadCustodyUtilitiesAndHardcodedEd25519Seed_AreDeleted()
    {
        Assert.False(File.Exists(Path.Combine(RepoRoot, "os", "IntoChat.OS", "Custody", "Host", "Custody", "NonDestructiveBrainCustodyMigrator.cs")));
        Assert.False(File.Exists(Path.Combine(RepoRoot, "os", "IntoChat.OS", "Custody", "Host", "Http", "LiveHttpProber.cs")));

        var codecPath = Path.Combine(RepoRoot, "software", "intochat", "marketplace", "Runtime", "Shell", "Skills", "SkillSigningAndWeightCodec.cs");
        var codecSource = File.ReadAllText(codecPath);
        Assert.DoesNotContain("intochat-first-party-skill-ed25519-publisher-v1", codecSource, StringComparison.Ordinal);
    }
}
