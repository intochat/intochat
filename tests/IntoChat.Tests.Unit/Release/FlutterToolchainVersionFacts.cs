using IntoChat.Release.Distribution;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Release;

// Runs every build against a stand-in for the flutter command that records its arguments.
public sealed class FlutterToolchainVersionFacts : IDisposable
{
    private static readonly string[] Targets = ["windows", "linux", "macos", "apk", "appbundle", "ios", "ipa"];
    private readonly TempDirectory _ui = new("intochat-flutter-version-");

    public FlutterToolchainVersionFacts()
    {
        foreach (var directory in new[] { "windows/x64/runner/Release", "linux/x64/release/bundle", "macos/Build/Products/Release/IntoChat.app", "app/outputs/flutter-apk", "app/outputs/bundle/release", "ios/iphoneos/Runner.app", "ios/ipa" })
        {
            Directory.CreateDirectory(Path.Combine(_ui.Path, "build", directory));
        }

        File.WriteAllText(Path.Combine(_ui.Path, "build", "app", "outputs", "flutter-apk", "app-release.apk"), string.Empty);
        File.WriteAllText(Path.Combine(_ui.Path, "build", "app", "outputs", "bundle", "release", "app-release.aab"), string.Empty);
    }

    [Theory]
    [InlineData("0.47.0", "0.47.0", "0.47.0")]
    [InlineData("0.47.0-rc.4", "0.47.0-rc.4", "0.47.0")]
    public async Task EveryBuild_GetsThePackageVersion_AndAppleGetsItsThreeNumbers(string packageVersion, string expected, string expectedForApple)
    {
        foreach (var target in Targets)
        {
            var arguments = await BuildAsync(target, packageVersion);

            Assert.Equal(["build", target], arguments[..2]);
            var version = target is "macos" or "ios" or "ipa" ? expectedForApple : expected;
            Assert.Equal($"--build-name={version}", Assert.Single(arguments, static argument => argument.StartsWith("--build-name", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task ABuildWithoutAPackageVersion_LeavesTheVersionToThePubspec()
    {
        var arguments = await BuildAsync("macos", packageVersion: null);

        Assert.Equal(["build", "macos", "--release"], arguments);
    }

    public void Dispose() => _ui.Dispose();

    private async Task<string[]> BuildAsync(string target, string? packageVersion)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in for flutter is a shell script.");

        var ct = TestContext.Current.CancellationToken;
        var flutter = Path.Combine(_ui.Path, "flutter");
        var recorded = Path.Combine(_ui.Path, "arguments");
        await File.WriteAllTextAsync(flutter, $"#!/bin/sh\nprintf '%s\\n' \"$@\" > '{recorded}'\n", ct);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(flutter, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var toolchain = new FlutterToolchain(_ui.Path, packageVersion, flutter);
        _ = target switch
        {
            "windows" => await toolchain.BuildWindowsDesktopAsync(release: true, ct),
            "linux" => await toolchain.BuildLinuxDesktopAsync(release: true, ct, ClientPlatform.LinuxX64),
            "macos" => await toolchain.BuildMacOsDesktopAsync(release: true, ct),
            "apk" => await toolchain.BuildAndroidApkAsync(release: true, uiBase: null, ct),
            "appbundle" => await toolchain.BuildAndroidAppBundleAsync(release: true, uiBase: null, ct),
            "ios" => await toolchain.BuildIosAsync(release: true, codesign: false, uiBase: null, ct),
            _ => await toolchain.BuildIosAsync(release: true, codesign: true, uiBase: null, ct),
        };
        return await File.ReadAllLinesAsync(recorded, ct);
    }
}
