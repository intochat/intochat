part of 'download_app_modal.dart';

class _PlatformDownloadCard extends StatelessWidget {
  const _PlatformDownloadCard({
    required this.platform,
    required this.detected,
    required this.copied,
    required this.onOpenUrl,
    required this.onCopyCommand,
  });

  final GuestPlatformDownload platform;
  final bool detected;
  final bool copied;
  final void Function(Uri url)? onOpenUrl;
  final VoidCallback? onCopyCommand;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);

    return Container(
      key: ValueKey('download-platform-${platform.id}'),
      width: double.infinity,
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: c.surfacePage,
        borderRadius: BorderRadius.circular(UiTokens.of(context).card),
        border: Border.all(
          color: detected ? c.accent : c.borderHairline,
          width: detected ? 1.5 : 1,
        ),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Container(
                width: 30,
                height: 30,
                decoration: BoxDecoration(
                  color: detected ? c.accentTint : c.surfaceSunk,
                  borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
                ),
                alignment: Alignment.center,
                child: Icon(
                  platform.icon,
                  size: 16,
                  color: detected ? c.accent : c.textStrong,
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      platform.name,
                      style: UiType.textStyle(
                        13.5,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                    Text(
                      platform.subtitle,
                      style: UiType.textStyle(11.5, color: c.textMuted),
                    ),
                  ],
                ),
              ),
              if (detected)
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 3,
                  ),
                  decoration: BoxDecoration(
                    color: c.doneBg,
                    borderRadius: BorderRadius.circular(
                      UiTokens.of(context).pill,
                    ),
                  ),
                  child: Text(
                    'This device',
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: c.done,
                    ),
                  ),
                ),
            ],
          ),
          const SizedBox(height: 10),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              for (final asset in platform.assets)
                _AssetChip(
                  asset: asset,
                  onTap: onOpenUrl == null ? null : () => onOpenUrl!(asset.uri),
                ),
            ],
          ),
          if (platform.command != null) ...[
            const SizedBox(height: 10),
            Container(
              width: double.infinity,
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
                border: Border.all(color: c.borderHairline),
              ),
              child: Row(
                children: [
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          platform.commandLabel ?? 'Install command',
                          style: UiType.textStyle(
                            12,
                            weight: FontWeight.w600,
                            color: c.textMuted,
                          ),
                        ),
                        const SizedBox(height: 2),
                        SelectableText(
                          platform.command!,
                          style: UiType.codeStyle(11.5, color: c.textStrong),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 8),
                  GuestPillActionButton(
                    key: ValueKey('download-copy-${platform.id}'),
                    label: copied ? 'Copied' : 'Copy',
                    primary: false,
                    onTap: onCopyCommand,
                  ),
                ],
              ),
            ),
          ],
          if (platform.pwaHint != null) ...[
            const SizedBox(height: 10),
            Container(
              width: double.infinity,
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
              decoration: BoxDecoration(
                color: c.workingBg,
                borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
                border: Border.all(color: c.borderHairline),
              ),
              child: Text(
                platform.pwaHint!,
                style: UiType.textStyle(11.5, color: c.textBody),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class _AssetChip extends StatefulWidget {
  const _AssetChip({required this.asset, required this.onTap});

  final GuestDownloadAsset asset;
  final VoidCallback? onTap;

  @override
  State<_AssetChip> createState() => _AssetChipState();
}

class _AssetChipState extends State<_AssetChip> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = widget.asset.primary
        ? (_hover ? c.accentHover : c.accent)
        : (_hover ? c.barHoverOverlay : c.surfaceCard);
    final fg = widget.asset.primary ? c.onAccent : c.textStrong;

    return MouseRegion(
      cursor: widget.onTap != null
          ? SystemMouseCursors.click
          : SystemMouseCursors.basic,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        key: ValueKey('download-asset-${widget.asset.filename}'),
        onTap: widget.onTap,
        child: AnimatedContainer(
          duration: UiTokens.of(context).fast,
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
          decoration: BoxDecoration(
            color: bg,
            borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
            border: widget.asset.primary
                ? null
                : Border.all(color: c.borderHairline),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(LucideIcons.download, size: 12, color: fg),
              const SizedBox(width: 6),
              Text(
                widget.asset.filename,
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w600,
                  color: fg,
                ),
              ),
              const SizedBox(width: 6),
              Text(
                widget.asset.label,
                style: UiType.textStyle(
                  12,
                  color: fg.withValues(
                    alpha: widget.asset.primary ? 0.85 : 0.7,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

Future<void> showDownloadAppsDialog(
  BuildContext context, {
  void Function(Uri url)? onOpenUrl,
  Uri? downloadHubUri,
}) => showGeneralDialog<void>(
  context: context,
  barrierDismissible: true,
  barrierLabel: 'Download apps',
  barrierColor: UiColors.transparent,
  pageBuilder: (dialogContext, _, _) => DownloadAppModal(
    onClose: () => Navigator.of(dialogContext).pop(),
    onOpenUrl: onOpenUrl,
    downloadHubUri: downloadHubUri,
  ),
);
