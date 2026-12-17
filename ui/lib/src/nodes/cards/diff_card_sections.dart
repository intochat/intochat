part of 'diff_card_view.dart';

class _DiffFileSection extends StatelessWidget {
  const _DiffFileSection({
    required this.file,
    required this.badge,
    required this.expanded,
    required this.onToggle,
  });

  final DiffFileNode file;
  final (String, TagTone) badge;
  final bool expanded;
  final VoidCallback onToggle;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (badgeLabel, badgeTone) = badge;

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        MouseRegion(
          cursor: SystemMouseCursors.click,
          child: GestureDetector(
            key: ValueKey('diffFileToggle:${file.path}'),
            behavior: HitTestBehavior.opaque,
            onTap: onToggle,
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
              child: Row(
                children: [
                  Icon(
                    expanded
                        ? LucideIcons.chevronDown
                        : LucideIcons.chevronRight,
                    size: 14,
                    color: c.textMuted,
                  ),
                  const SizedBox(width: 6),
                  TagPill(label: badgeLabel, tone: badgeTone),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      file.path,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.tabularStyle(
                        12.5,
                        weight: FontWeight.w500,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  const SizedBox(width: 8),
                  _DiffStatChip(
                    additions: file.additions,
                    deletions: file.deletions,
                  ),
                ],
              ),
            ),
          ),
        ),
        if (expanded && file.hunks.isNotEmpty)
          Container(
            decoration: BoxDecoration(
              border: Border(top: BorderSide(color: c.borderHairline)),
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                for (var h = 0; h < file.hunks.length; h++)
                  _DiffHunkBlock(hunk: file.hunks[h]),
              ],
            ),
          ),
      ],
    );
  }
}

class _DiffHunkBlock extends StatelessWidget {
  const _DiffHunkBlock({required this.hunk});

  final DiffHunkNode hunk;

  List<({int? oldNo, int? newNo, String line, _DiffLineKind kind})>
  _parsedLines() {
    var (oldLine, newLine) = parseDiffHunkStart(hunk.header);

    final result =
        <({int? oldNo, int? newNo, String line, _DiffLineKind kind})>[];
    for (final raw in hunk.lines) {
      if (raw.startsWith('+') && !raw.startsWith('+++')) {
        result.add((
          oldNo: null,
          newNo: newLine++,
          line: raw,
          kind: _DiffLineKind.added,
        ));
      } else if (raw.startsWith('-') && !raw.startsWith('---')) {
        result.add((
          oldNo: oldLine++,
          newNo: null,
          line: raw,
          kind: _DiffLineKind.deleted,
        ));
      } else if (raw.startsWith(r'\')) {
        result.add((
          oldNo: null,
          newNo: null,
          line: raw,
          kind: _DiffLineKind.meta,
        ));
      } else {
        result.add((
          oldNo: oldLine++,
          newNo: newLine++,
          line: raw,
          kind: _DiffLineKind.context,
        ));
      }
    }
    return result;
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final rows = _parsedLines();
    const codeBase = TextStyle(
      fontFamily: UiType.monoFamily,
      fontFamilyFallback: UiType.monoFallback,
      fontSize: 12,
      height: 1.45,
      fontFeatures: UiType.tabular,
    );

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (hunk.header.isNotEmpty)
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 5),
            color: c.surfaceSunk,
            child: Text(
              hunk.header,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: codeBase.copyWith(fontSize: 11.5, color: c.textMuted),
            ),
          ),
        for (final row in rows) _buildRow(c, codeBase, row),
      ],
    );
  }

  Widget _buildRow(
    UiColors c,
    TextStyle codeBase,
    ({int? oldNo, int? newNo, String line, _DiffLineKind kind}) row,
  ) {
    final (bg, fg, barColor) = switch (row.kind) {
      _DiffLineKind.added => (
        c.doneBg.withValues(alpha: c.isDark ? 0.45 : 0.7),
        c.done,
        c.done,
      ),
      _DiffLineKind.deleted => (
        c.errorBg.withValues(alpha: c.isDark ? 0.45 : 0.7),
        c.error,
        c.error,
      ),
      _DiffLineKind.meta => (c.surfaceSunk, c.textSubtle, c.borderHairline),
      _DiffLineKind.context => (null, c.textBody, null),
    };

    return Container(
      decoration: BoxDecoration(
        color: bg,
        border: barColor != null
            ? Border(left: BorderSide(color: barColor, width: 2.5))
            : null,
      ),
      padding: EdgeInsets.only(
        left: barColor != null ? 7.5 : 10,
        right: 12,
        top: 1.5,
        bottom: 1.5,
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SizedBox(
            width: 30,
            child: Text(
              row.oldNo?.toString() ?? '',
              textAlign: TextAlign.right,
              style: codeBase.copyWith(fontSize: 12, color: c.textSubtle),
            ),
          ),
          const SizedBox(width: 6),
          SizedBox(
            width: 30,
            child: Text(
              row.newNo?.toString() ?? '',
              textAlign: TextAlign.right,
              style: codeBase.copyWith(fontSize: 12, color: c.textSubtle),
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Text(row.line, style: codeBase.copyWith(color: fg)),
          ),
        ],
      ),
    );
  }
}

enum _DiffLineKind { context, added, deleted, meta }
