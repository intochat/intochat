# Template cask: version, channel, and SHA-256 digests are populated during release packaging (IntoChat.AppHost).
cask "intochat" do
  arch arm: "arm64", intel: "x64"

  version "PENDING_RELEASE_VERSION"
  sha256 arm:   "PENDING_RELEASE_SHA256_OSX_ARM64",
         intel: "PENDING_RELEASE_SHA256_OSX_X64"

  url "https://github.com/intochat/intochat/releases/download/v#{version}/intochat-osx-#{arch}.tar.gz"
  name "IntoChat OS"
  desc "Local-first AI operating system with Ino, live C# micro-apps, and ArtCraft studios"
  homepage "https://intochat.io"

  depends_on macos: ">= :sonoma"

  app "IntoChat OS.app"
  binary "#{appdir}/IntoChat OS.app/Contents/Resources/cli/intochat"

  postflight do
    system_command "/usr/bin/xattr",
                   args: ["-dr", "com.apple.quarantine", "#{appdir}/IntoChat OS.app"],
                   must_succeed: false
  end

  uninstall quit:   "io.intochat.os",
            signal: [["TERM", "IntoChat.OS"], ["TERM", "IntoChat.Kernel"]]

  zap trash: [
    "~/.intochat/logs",
    "~/.intochat/run",
    "~/.intochat/state",
  ]
end
