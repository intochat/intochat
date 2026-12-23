using IntoChat.Provisioning.Software;
using IntoChat.Software.IntoChat.Shell;

namespace IntoChat.Aspire.Hosting.Tests.Unit;

public sealed class ShellDevHostingFacts
{
    [Fact]
    public void UiDirectoryResolvesFromAnyDepthUnderTheRepository()
    {
        var fromTestOutput = ShellDevHosting.ResolveUiDirectory(AppContext.BaseDirectory);
        Assert.True(File.Exists(Path.Combine(fromTestOutput, "pubspec.yaml")), $"No UI package at '{fromTestOutput}'.");
        Assert.EndsWith(Path.DirectorySeparatorChar + "ui", fromTestOutput, StringComparison.OrdinalIgnoreCase);

        var deeper = Path.Combine(AppContext.BaseDirectory, "nested", "deeper", "still");
        Assert.Equal(fromTestOutput, ShellDevHosting.ResolveUiDirectory(deeper));
    }

    [Fact]
    public void AnExplicitWorkingDirectoryWins()
    {
        var absolute = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "shell-ui"));
        Assert.Equal(absolute, ShellDevHosting.ResolveUiDirectory(AppContext.BaseDirectory, absolute));
        Assert.Equal(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "relative")),
            ShellDevHosting.ResolveUiDirectory(AppContext.BaseDirectory, "relative"));
    }

    [Fact]
    public void ShellPackageIsDiscoverableInSoftwareCatalog()
    {
        var uiDir = ShellDevHosting.ResolveUiDirectory(AppContext.BaseDirectory);
        var repoRoot = Directory.GetParent(uiDir)!.FullName;
        var discovered = SoftwareCatalog.Discover(Path.Combine(repoRoot, "software"));

        var shell = Assert.Single(discovered, static item => item.Descriptor.Id == ShellPackage.SoftwareId);
        Assert.Equal("IntoChat Shell", shell.Descriptor.Title);
        Assert.Equal("shell", shell.Descriptor.Hosting?.ResourceName);
        Assert.Equal("IntoChatOS:Modules:shell:Options", shell.Descriptor.Hosting?.OptionsSection);
    }
}
