using IntoChat.Software;

namespace IntoChat.Software.Hanzhad.PinVault;

[SoftwarePackage("hanzhad", "pin-vault", "2.1.0")]
public sealed class PinVaultPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("hanzhad", "pin-vault"), "2.1.0")
    {
        Title = "Pin Vault",
        Description = "Hardware-backed secret custody companion for API keys, signing keys, and SlotProxyAuthBridge credentials.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        Binaries =
        [
            SoftwareBinary.ForRid("win-x64", "https://github.com/hanzhad/pin-vault/releases/download/v2.1.0/pin-vault-v2.1.0-x86_64-pc-windows-msvc.zip", "3acc657d332c8992a1d4140515344c03fa592d930eecce5d8c10b36ed8cbc1b7", "pin-vault.exe"),
            SoftwareBinary.ForRid("win-arm64", "https://github.com/hanzhad/pin-vault/releases/download/v2.1.0/pin-vault-v2.1.0-x86_64-pc-windows-msvc.zip", "3acc657d332c8992a1d4140515344c03fa592d930eecce5d8c10b36ed8cbc1b7", "pin-vault.exe"),
            SoftwareBinary.ForRid("osx-arm64", "https://github.com/hanzhad/pin-vault/releases/download/v2.1.0/pin-vault-v2.1.0-aarch64-apple-darwin.tar.gz", "56e9d69f615675006577546ef76c3862e18bcf444f4373fa87201d37a53f5f2f", "pin-vault"),
            SoftwareBinary.ForRid("osx-x64", "https://github.com/hanzhad/pin-vault/releases/download/v2.1.0/pin-vault-v2.1.0-x86_64-apple-darwin.tar.gz", "91e2c5c867338f1b144da598f429a9c24a80fd8d332d862f5973877eeab01b32", "pin-vault"),
            SoftwareBinary.ForRid("linux-x64", "https://github.com/hanzhad/pin-vault/releases/download/v2.1.0/pin-vault-v2.1.0-x86_64-unknown-linux-musl.tar.gz", "bec47265ca7d84c6ef7cb6f3fb6c8f95062ae27dcc00cdcfd79acd1c8a44f628", "pin-vault"),
            SoftwareBinary.ForRid("linux-arm64", "https://github.com/hanzhad/pin-vault/releases/download/v2.1.0/pin-vault-v2.1.0-aarch64-unknown-linux-musl.tar.gz", "299fa399d1548017b8262243ad4a074ebf5ba7d758020180a227c3c7e59f5efd", "pin-vault"),
        ],
        ProvidesNeuronAliases = ["IVault"],
    };
}
