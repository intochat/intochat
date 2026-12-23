using IntoChat.Sdk.Wire;
using IntoChat.Software;

namespace IntoChat.Software.Flutter;

[SoftwarePackage("flutter", "flutter", "3.41.0")]
public sealed class FlutterToolchainSoftware : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("flutter", "flutter");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "3.41.0")
    {
        Title = "Flutter SDK Toolchain",
        Description = "Build and hot-reload toolchain required only when compiling or live-developing intochat/ui. Never downloaded on end-user machines or Cloud production.",
        Category = SoftwareCategory.Toolchain,
        Delivery = SoftwareDeliveryKind.ToolchainArchive,
        Isolation = SoftwareIsolation.OsNativeSandbox,
        Binaries =
        [
            SoftwareBinary.ForRid(
                "win-x64",
                "https://storage.googleapis.com/flutter_infra_release/releases/stable/windows/flutter_windows_3.41.0-stable.zip",
                "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                "flutter/bin/flutter.bat"),
            SoftwareBinary.ForRid(
                "osx-arm64",
                "https://storage.googleapis.com/flutter_infra_release/releases/stable/macos/flutter_macos_arm64_3.41.0-stable.zip",
                "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                "flutter/bin/flutter"),
            SoftwareBinary.ForRid(
                "linux-x64",
                "https://storage.googleapis.com/flutter_infra_release/releases/stable/linux/flutter_linux_3.41.0-stable.tar.xz",
                "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                "flutter/bin/flutter"),
        ],
    };
}
