part of 'download_app_modal.dart';

class GuestDownloadAsset {
  const GuestDownloadAsset({
    required this.filename,
    required this.label,
    this.primary = false,
  });

  final String filename;
  final String label;
  final bool primary;

  Uri get uri => Uri.parse('$kReleaseDownloadBase/$filename');
}

@immutable
class GuestPlatformDownload {
  const GuestPlatformDownload({
    required this.id,
    required this.name,
    required this.subtitle,
    required this.icon,
    required this.assets,
    this.commandLabel,
    this.command,
    this.pwaHint,
  });

  final String id;
  final String name;
  final String subtitle;
  final IconData icon;
  final List<GuestDownloadAsset> assets;
  final String? commandLabel;
  final String? command;
  final String? pwaHint;
}

const List<GuestPlatformDownload> kGuestPlatformDownloads = [
  GuestPlatformDownload(
    id: 'windows',
    name: 'Windows',
    subtitle: 'Windows 10/11 · x64',
    icon: LucideIcons.monitor,
    assets: [
      GuestDownloadAsset(
        filename: 'IntoChat-Setup-win-x64.exe',
        label: 'Installer',
        primary: true,
      ),
      GuestDownloadAsset(
        filename: 'intochat-win-x64.zip',
        label: 'Portable ZIP',
      ),
    ],
    commandLabel: '1-line PowerShell',
    command: 'irm $kReleaseDownloadBase/install.ps1 | iex',
  ),
  GuestPlatformDownload(
    id: 'macos',
    name: 'macOS',
    subtitle: 'Apple Silicon · arm64',
    icon: LucideIcons.laptop,
    assets: [
      GuestDownloadAsset(
        filename: 'IntoChat-macos-arm64.dmg',
        label: 'Apple Silicon DMG',
        primary: true,
      ),
      GuestDownloadAsset(
        filename: 'intochat-osx-arm64.tar.gz',
        label: 'Archive',
      ),
    ],
    commandLabel: '1-line Terminal',
    command: 'curl -fsSL $kReleaseDownloadBase/install.sh | sh',
  ),
  GuestPlatformDownload(
    id: 'linux',
    name: 'Linux',
    subtitle: 'Desktop & Server · x64',
    icon: LucideIcons.terminal,
    assets: [
      GuestDownloadAsset(
        filename: 'IntoChat-linux-x86_64.AppImage',
        label: 'AppImage',
        primary: true,
      ),
      GuestDownloadAsset(
        filename: 'intochat-linux-amd64.deb',
        label: 'Debian / Ubuntu',
      ),
      GuestDownloadAsset(
        filename: 'intochat-linux-x64.tar.gz',
        label: 'Tarball',
      ),
    ],
  ),
  GuestPlatformDownload(
    id: 'android',
    name: 'Android',
    subtitle: 'Direct APK & Chrome PWA',
    icon: LucideIcons.smartphone,
    assets: [
      GuestDownloadAsset(
        filename: 'intochat-android.apk',
        label: 'Android APK',
        primary: true,
      ),
    ],
    pwaHint: 'Or install in Chrome: open menu → Add to Home screen for fullscreen PWA.',
  ),
  GuestPlatformDownload(
    id: 'ios',
    name: 'iOS',
    subtitle: '2-Tap PWA & Unsigned IPA',
    icon: LucideIcons.tabletSmartphone,
    assets: [
      GuestDownloadAsset(
        filename: 'intochat-ios-unsigned.ipa',
        label: 'Unsigned IPA',
      ),
    ],
    pwaHint: '2-tap Safari PWA: tap Share (↑) → Add to Home Screen. Runs fullscreen with zero App Store friction.',
  ),
];

