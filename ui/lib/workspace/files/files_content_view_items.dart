part of 'files_content_view.dart';

class _ListHeaderDelegate extends SliverPersistentHeaderDelegate {
  const _ListHeaderDelegate({
    required this.sortField,
    required this.ascending,
    required this.onSort,
  });

  final FilesSortField sortField;
  final bool ascending;
  final ValueChanged<FilesSortField> onSort;

  @override
  double get minExtent => 30;

  @override
  double get maxExtent => 30;

  @override
  bool shouldRebuild(_ListHeaderDelegate old) =>
      old.sortField != sortField || old.ascending != ascending;

  @override
  Widget build(
    BuildContext context,
    double shrinkOffset,
    bool overlapsContent,
  ) {
    final c = UiColors.of(context);
    Widget col(
      String label,
      FilesSortField field, {
      int flex = 1,
      double? width,
      TextAlign align = TextAlign.left,
    }) {
      final active = sortField == field;
      final content = GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: () => onSort(field),
        child: Row(
          mainAxisAlignment: align == TextAlign.right
              ? MainAxisAlignment.end
              : MainAxisAlignment.start,
          children: [
            Flexible(
              child: Text(
                label,
                style: UiType.textStyle(
                  12,
                  weight: active ? FontWeight.w600 : FontWeight.w500,
                  color: active ? c.textStrong : c.textMuted,
                ),
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
              ),
            ),
            if (active) ...[
              const SizedBox(width: 3),
              Icon(
                ascending ? LucideIcons.chevronUp : LucideIcons.chevronDown,
                size: 12,
                color: c.textStrong,
              ),
            ],
          ],
        ),
      );
      if (width != null) return SizedBox(width: width, child: content);
      return Expanded(flex: flex, child: content);
    }

    return Container(
      height: 30,
      padding: const EdgeInsets.symmetric(horizontal: 14),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: LayoutBuilder(
        builder: (context, constraints) {
          final w = constraints.maxWidth;
          final showType = w >= 420;
          final showModified = w >= 360;
          final showSize = w >= 260;
          return Row(
            children: [
              col('Name', FilesSortField.name, flex: 4),
              if (showType) col('Type', FilesSortField.type, width: 78),
              if (showSize)
                col(
                  'Size',
                  FilesSortField.size,
                  width: 84,
                  align: TextAlign.right,
                ),
              if (showModified) ...[
                const SizedBox(width: 14),
                col('Modified', FilesSortField.modified, width: 96),
              ],
            ],
          );
        },
      ),
    );
  }
}

class _FileListRow extends StatelessWidget {
  const _FileListRow({
    required this.item,
    required this.index,
    required this.selected,
    required this.onTap,
    required this.onDoubleTap,
  });

  final FileItemDto item;
  final int index;
  final bool selected;
  final VoidCallback onTap;
  final VoidCallback onDoubleTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = selected
        ? c.accent
        : index.isOdd
        ? c.surfaceSunk.withValues(alpha: 0.45)
        : UiColors.transparent;
    final fg = selected ? c.onAccent : c.textStrong;
    final metaFg = selected ? c.onAccent.withValues(alpha: 0.85) : c.textMuted;

    return GestureDetector(
      key: ValueKey('files-row:${item.id}'),
      behavior: HitTestBehavior.opaque,
      onTap: onTap,
      onDoubleTap: onDoubleTap,
      child: Container(
        height: 32,
        padding: const EdgeInsets.symmetric(horizontal: 14),
        color: bg,
        child: LayoutBuilder(
          builder: (context, constraints) {
            final w = constraints.maxWidth;
            final showType = w >= 420;
            final showModified = w >= 360;
            final showSize = w >= 260;
            return Row(
              children: [
                Expanded(
                  flex: 4,
                  child: Row(
                    children: [
                      Icon(
                        iconForFileItem(item),
                        size: 17,
                        color: selected
                            ? c.onAccent
                            : (item.isFolder ? c.accent : c.textMuted),
                      ),
                      const SizedBox(width: 8),
                      Expanded(
                        child: Text(
                          item.name,
                          style: UiType.textStyle(
                            13.5,
                            weight: FontWeight.w500,
                            color: fg,
                          ),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    ],
                  ),
                ),
                if (showType)
                  SizedBox(
                    width: 78,
                    child: Text(
                      item.typeLabel,
                      style: UiType.textStyle(13, color: metaFg),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                if (showSize)
                  SizedBox(
                    width: 84,
                    child: Text(
                      item.isFolder ? '—' : formatByteSize(item.sizeBytes),
                      textAlign: TextAlign.right,
                      style: UiType.textStyle(13, color: metaFg, tnum: true),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                if (showModified) ...[
                  const SizedBox(width: 14),
                  SizedBox(
                    width: 96,
                    child: Text(
                      _formatDate(item.modifiedAt),
                      style: UiType.textStyle(13, color: metaFg, tnum: true),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                ],
              ],
            );
          },
        ),
      ),
    );
  }
}

class _FileGridTile extends StatelessWidget {
  const _FileGridTile({
    required this.item,
    required this.selected,
    required this.onTap,
    required this.onDoubleTap,
  });

  final FileItemDto item;
  final bool selected;
  final VoidCallback onTap;
  final VoidCallback onDoubleTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return GestureDetector(
      key: ValueKey('files-tile:${item.id}'),
      onTap: onTap,
      onDoubleTap: onDoubleTap,
      child: Container(
        padding: const EdgeInsets.all(10),
        decoration: BoxDecoration(
          color: selected ? c.accentTint : c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(
            color: selected ? c.accent : c.borderHairline,
            width: selected ? 1.5 : 1,
          ),
        ),
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            Icon(
              iconForFileItem(item),
              size: 34,
              color: item.isFolder ? c.accent : c.textMuted,
            ),
            const SizedBox(height: 10),
            Text(
              item.name,
              textAlign: TextAlign.center,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
            ),
          ],
        ),
      ),
    );
  }
}
