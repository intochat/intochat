using IntoChat.Provisioning.Software;
using IntoChat.Software.Flutter;
using IntoChat.Software.IntoChat.Ui;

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
    public void UiAndFlutterToolchainPackagesAreDiscoverableWithSeparatedBuildRequires()
    {
        var uiDir = ShellDevHosting.ResolveUiDirectory(AppContext.BaseDirectory);
        var repoRoot = Directory.GetParent(uiDir)!.FullName;
        var discovered = SoftwareCatalog.Discover(Path.Combine(repoRoot, "software"));

        var ui = Assert.Single(discovered, static item => item.Descriptor.Id == UiPackage.SoftwareId);
        Assert.Equal("IntoChat UI", ui.Descriptor.Title);
        Assert.Equal("ui", ui.Descriptor.Hosting?.ResourceName);
        Assert.Equal("IntoChatOS:Modules:ui:Options", ui.Descriptor.Hosting?.OptionsSection);
        Assert.Empty(ui.Descriptor.Requires);
        Assert.Contains(FlutterToolchainSoftware.SoftwareId, ui.Descriptor.BuildRequires);

        var flutter = Assert.Single(discovered, static item => item.Descriptor.Id == FlutterToolchainSoftware.SoftwareId);
        Assert.Equal(IntoChat.Sdk.Wire.SoftwareCategory.Toolchain, flutter.Descriptor.Category);
    }
}
