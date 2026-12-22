using IntoChat.Software;

namespace IntoChat.Software.Hanzhad.CiRunners;

[SoftwarePackage("hanzhad", "ci-runners", "1.1.0")]
public sealed class CiRunnersPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("hanzhad", "ci-runners"), "1.1.0")
    {
        Title = "CI Runners",
        Description = "Confined test and release verification runner for isolated workspace builds.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = true,
        Binaries =
        [
            SoftwareBinary.ForRid("win-arm64", "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/ci-runners-windows-arm64.exe", "bc9459328b887b7673e379a4a49b2e9812d5198b3fa3f3eadc23644402e20e86", "ci-runners.exe"),
            SoftwareBinary.ForRid("osx-arm64", "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/ci-runners-darwin-arm64", "07bfd8f8d618797fe88050898e3db4c58265f52df7975c1a12c561e1508be5ad", "ci-runners"),
            SoftwareBinary.ForRid("linux-x64", "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/ci-runners-linux-amd64", "191aab7cda441238f476141728d350e5c840b118858268b1faa265e5fb92c368", "ci-runners"),
            SoftwareBinary.ForRid("linux-arm64", "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/ci-runners-linux-arm64", "bdd079a86e8166e809ecc1636744ccdbc4eda27823e04af9c0a8b2aed9e614d5", "ci-runners"),
        ],
        ProvidesNeuronAliases = ["ICiRunner"],
        Requires = [new SoftwareId("hanzhad", "devcontainers")],
    };
}
