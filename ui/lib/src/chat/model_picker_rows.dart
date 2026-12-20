part of 'model_picker.dart';

class _RecommendedQuickRow extends StatelessWidget {
  const _RecommendedQuickRow({required this.active, required this.onTap});

  final bool active;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final accent = _appleAccent(c);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 8),
      child: MouseRegion(
        cursor: onTap != null
            ? SystemMouseCursors.click
            : SystemMouseCursors.basic,
        child: GestureDetector(
          key: const ValueKey('model-picker-recommended-row'),
          behavior: HitTestBehavior.opaque,
          onTap: onTap,
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 9),
            decoration: BoxDecoration(
              color: active ? accent.withValues(alpha: 0.14) : _appleTile2(c),
              borderRadius: BorderRadius.circular(10),
              border: Border.all(
                color: active
                    ? accent.withValues(alpha: 0.55)
                    : c.borderHairline,
              ),
            ),
            child: Row(
              children: [
                Container(
                  width: 8,
                  height: 8,
                  decoration: BoxDecoration(
                    shape: BoxShape.circle,
                    color: accent,
                  ),
                ),
                const SizedBox(width: 9),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'Recommended',
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                      const SizedBox(height: 1),
                      Text(
                        'Auto: Local <2s else Spark',
                        style: UiType.textStyle(11.5, color: c.textMuted),
                      ),
                    ],
                  ),
                ),
                if (active) Icon(LucideIcons.check, size: 14, color: accent),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _SectionHeader extends StatelessWidget {
  const _SectionHeader({super.key, required this.title});

  final String title;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(12, 2, 12, 4),
      child: Text(
        title,
        style: UiType.textStyle(
          11.5,
          weight: FontWeight.w600,
          color: c.textSubtle,
        ),
      ),
    );
  }
}


class _LocalGgufDownloadRow extends StatelessWidget {
  const _LocalGgufDownloadRow({
    required this.gguf,
    required this.downloading,
    required this.downloaded,
    required this.onDownload,
    required this.onUse,
  });

  final _SuggestedLocalGguf gguf;
  final bool downloading;
  final bool downloaded;
  final VoidCallback onDownload;
  final VoidCallback? onUse;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final accent = _appleAccent(c);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 3),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
        decoration: BoxDecoration(
          color: _appleTile2(c),
          borderRadius: BorderRadius.circular(8),
          border: Border.all(color: c.borderHairline),
        ),
        child: Row(
          children: [
            Icon(LucideIcons.hardDrive, size: 14, color: c.textMuted),
            const SizedBox(width: 8),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    gguf.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  Text(
                    '${gguf.sizeLabel} Â· ${gguf.ramLabel}',
                    style: UiType.textStyle(11, color: c.textMuted),
                  ),
                ],
              ),
            ),
            const SizedBox(width: 8),
            if (downloaded && onUse != null)
              TextButton(
                style: TextButton.styleFrom(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 4,
                  ),
                  minimumSize: Size.zero,
                  tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                ),
                onPressed: onUse,
                child: Text(
                  'Use',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: accent,
                  ),
                ),
              )
            else
              OutlinedButton(
                key: ValueKey('model-picker-download-${gguf.id}'),
                style: OutlinedButton.styleFrom(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 5,
                  ),
                  minimumSize: Size.zero,
                  tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  side: BorderSide(color: c.borderInput),
                ),
                onPressed: downloading ? null : onDownload,
                child: Text(
                  downloading ? 'Downloadingâ€¦' : 'Download',
                  style: UiType.textStyle(
                    11,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
          ],
        ),
      ),
    );
  }
}
