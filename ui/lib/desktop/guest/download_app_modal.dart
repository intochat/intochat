import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'guest_status_pill.dart';

part 'download_app_modal_models.dart';
part 'download_app_modal_cards.dart';

const String kReleaseDownloadBase =
    'https://github.com/intochat/intochat/releases/latest/download';

@immutable
class DownloadAppModal extends StatefulWidget {
  const DownloadAppModal({
    super.key,
    required this.onClose,
    this.onOpenUrl,
    this.downloadHubUri,
  });

  final VoidCallback onClose;
  final void Function(Uri url)? onOpenUrl;
  final Uri? downloadHubUri;

  @override
  State<DownloadAppModal> createState() => _DownloadAppModalState();
}

class _DownloadAppModalState extends State<DownloadAppModal> {
  String? _copiedPlatformId;

  String? _detectedPlatformId(TargetPlatform platform) => switch (platform) {
    TargetPlatform.windows => 'windows',
    TargetPlatform.macOS => 'macos',
    TargetPlatform.linux => 'linux',
    TargetPlatform.android => 'android',
    TargetPlatform.iOS => 'ios',
    TargetPlatform.fuchsia => null,
  };

  Future<void> _copyCommand(String platformId, String command) async {
    await Clipboard.setData(ClipboardData(text: command));
    if (!mounted) return;
    setState(() => _copiedPlatformId = platformId);
    Future<void>.delayed(const Duration(milliseconds: 1600), () {
      if (mounted && _copiedPlatformId == platformId) {
        setState(() => _copiedPlatformId = null);
      }
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final detectedId = _detectedPlatformId(Theme.of(context).platform);
    final ordered = [...kGuestPlatformDownloads];
    if (detectedId != null) {
      final idx = ordered.indexWhere((p) => p.id == detectedId);
      if (idx > 0) {
        final match = ordered.removeAt(idx);
        ordered.insert(0, match);
      }
    }
    final hubUri =
        widget.downloadHubUri ?? Uri.parse('https://intochat.io/download');

    return GestureDetector(
      key: const ValueKey('download-app-modal'),
      behavior: HitTestBehavior.opaque,
      onTap: widget.onClose,
      child: ColoredBox(
        color: c.scrim,
        child: Center(
          child: GestureDetector(
            onTap: () {},
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 720, maxHeight: 620),
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Material(
                  color: c.surfaceCard,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(
                      UiTokens.of(context).panel,
                    ),
                    side: BorderSide(color: c.borderHairline),
                  ),
                  elevation: 0,
                  child: Container(
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).panel,
                      ),
                      boxShadow: UiShadows.xl(c),
                    ),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Padding(
                          padding: const EdgeInsets.fromLTRB(20, 18, 14, 14),
                          child: Row(
                            children: [
                              Container(
                                width: 34,
                                height: 34,
                                decoration: BoxDecoration(
                                  color: c.accentTint,
                                  borderRadius: BorderRadius.circular(
                                    UiTokens.of(context).sm,
                                  ),
                                ),
                                alignment: Alignment.center,
                                child: Icon(
                                  LucideIcons.download,
                                  size: 18,
                                  color: c.accent,
                                ),
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Text(
                                      'Download IntoChat OS',
                                      style: UiType.textStyle(
                                        15,
                                        weight: FontWeight.w700,
                                        color: c.textStrong,
                                      ),
                                    ),
                                    const SizedBox(height: 2),
                                    Text(
                                      'Native builds for all 5 platforms · Official GitHub Releases',
                                      style: UiType.textStyle(
                                        12,
                                        color: c.textMuted,
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                              IconButton(
                                key: const ValueKey('download-modal-close'),
                                tooltip: 'Close',
                                onPressed: widget.onClose,
                                icon: Icon(
                                  LucideIcons.x,
                                  size: 18,
                                  color: c.textMuted,
                                ),
                              ),
                            ],
                          ),
                        ),
                        Divider(height: 1, color: c.borderHairline),
                        Flexible(
                          child: SingleChildScrollView(
                            padding: const EdgeInsets.all(16),
                            child: Column(
                              children: [
                                for (var i = 0; i < ordered.length; i++) ...[
                                  if (i > 0) const SizedBox(height: 10),
                                  _PlatformDownloadCard(
                                    platform: ordered[i],
                                    detected: ordered[i].id == detectedId,
                                    copied: _copiedPlatformId == ordered[i].id,
                                    onOpenUrl: widget.onOpenUrl,
                                    onCopyCommand: ordered[i].command == null
                                        ? null
                                        : () => _copyCommand(
                                            ordered[i].id,
                                            ordered[i].command!,
                                          ),
                                  ),
                                ],
                              ],
                            ),
                          ),
                        ),
                        Divider(height: 1, color: c.borderHairline),
                        Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 20,
                            vertical: 12,
                          ),
                          child: Row(
                            children: [
                              Expanded(
                                child: Text(
                                  'Want to share this page? Open /download in your browser.',
                                  style: UiType.textStyle(
                                    12,
                                    color: c.textMuted,
                                  ),
                                ),
                              ),
                              const SizedBox(width: 12),
                              GuestPillActionButton(
                                key: const ValueKey('download-modal-open-hub'),
                                label: 'Open /download Hub ↗',
                                primary: true,
                                onTap: widget.onOpenUrl == null
                                    ? null
                                    : () => widget.onOpenUrl!(hubUri),
                              ),
                            ],
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

