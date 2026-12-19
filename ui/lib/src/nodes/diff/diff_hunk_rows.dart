part of 'diff_view.dart';

final class _ResolvedDiffLine {
  const _ResolvedDiffLine({
    required this.entry,
    required this.oldNo,
    required this.newNo,
  });

  final DiffLineEntry entry;
  final int? oldNo;
  final int? newNo;
}

final class _SplitDiffPair {
  const _SplitDiffPair({required this.left, required this.right});

  final _ResolvedDiffLine? left;
  final _ResolvedDiffLine? right;
}

List<_ResolvedDiffLine> _resolveHunkLines(DiffHunkEntry hunk) {
  var (oldCursor, newCursor) = parseDiffHunkStart(hunk.header);
  final resolved = <_ResolvedDiffLine>[];
  for (final line in hunk.lines) {
    switch (line.kind) {
      case DiffLineKind.context:
        final oldNo = line.oldLine ?? oldCursor;
        final newNo = line.newLine ?? newCursor;
        oldCursor = oldNo + 1;
        newCursor = newNo + 1;
        resolved.add(
          _ResolvedDiffLine(entry: line, oldNo: oldNo, newNo: newNo),
        );
      case DiffLineKind.removed:
        final oldNo = line.oldLine ?? oldCursor;
        oldCursor = oldNo + 1;
        resolved.add(_ResolvedDiffLine(entry: line, oldNo: oldNo, newNo: null));
      case DiffLineKind.added:
        final newNo = line.newLine ?? newCursor;
        newCursor = newNo + 1;
        resolved.add(_ResolvedDiffLine(entry: line, oldNo: null, newNo: newNo));
    }
  }
  return resolved;
}

List<_SplitDiffPair> _pairSplitLines(List<_ResolvedDiffLine> resolved) {
  final pairs = <_SplitDiffPair>[];
  var i = 0;
  while (i < resolved.length) {
    final item = resolved[i];
    if (item.entry.kind == DiffLineKind.context) {
      pairs.add(_SplitDiffPair(left: item, right: item));
      i++;
      continue;
    }
    if (item.entry.kind == DiffLineKind.removed) {
      final removedStart = i;
      while (i < resolved.length &&
          resolved[i].entry.kind == DiffLineKind.removed) {
        i++;
      }
      final addedStart = i;
      while (i < resolved.length &&
          resolved[i].entry.kind == DiffLineKind.added) {
        i++;
      }
      final removedCount = addedStart - removedStart;
      final addedCount = i - addedStart;
      final count = math.max(removedCount, addedCount);
      for (var k = 0; k < count; k++) {
        pairs.add(
          _SplitDiffPair(
            left: k < removedCount ? resolved[removedStart + k] : null,
            right: k < addedCount ? resolved[addedStart + k] : null,
          ),
        );
      }
      continue;
    }
    pairs.add(_SplitDiffPair(left: null, right: item));
    i++;
  }
  return pairs;
}

class _SplitHunkRow extends StatelessWidget {
  const _SplitHunkRow({
    required this.pair,
    required this.enabled,
    required this.onTapGutter,
  });

  final _SplitDiffPair pair;
  final bool enabled;
  final ValueChanged<int> onTapGutter;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return IntrinsicHeight(
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Expanded(
            child: _SplitCell(
              item: pair.left,
              isRight: false,
              enabled: enabled,
              onTapGutter: onTapGutter,
            ),
          ),
          Container(width: 1, color: c.borderHairline),
          Expanded(
            child: _SplitCell(
              item: pair.right,
              isRight: true,
              enabled: enabled,
              onTapGutter: onTapGutter,
            ),
          ),
        ],
      ),
    );
  }
}

class _SplitCell extends StatelessWidget {
  const _SplitCell({
    required this.item,
    required this.isRight,
    required this.enabled,
    required this.onTapGutter,
  });

  final _ResolvedDiffLine? item;
  final bool isRight;
  final bool enabled;
  final ValueChanged<int> onTapGutter;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final line = item;
    if (line == null) {
      return Container(color: c.surfaceSunk.withValues(alpha: 0.45));
    }
    final bg = switch (line.entry.kind) {
      DiffLineKind.added => c.doneBg,
      DiffLineKind.removed => c.errorBg,
      DiffLineKind.context => UiColors.transparent,
    };
    final prefix = switch (line.entry.kind) {
      DiffLineKind.added => '+',
      DiffLineKind.removed => '-',
      DiffLineKind.context => ' ',
    };
    final textColor = switch (line.entry.kind) {
      DiffLineKind.added => c.done,
      DiffLineKind.removed => c.error,
      DiffLineKind.context => c.textBody,
    };
    final lineNo = isRight ? line.newNo : line.oldNo;
    final targetLine = isRight
        ? (line.newNo ?? line.oldNo)
        : (line.oldNo ?? line.newNo);

    return Container(
      color: bg,
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          InkWell(
            onTap: enabled && targetLine != null
                ? () => onTapGutter(targetLine)
                : null,
            child: SizedBox(
              width: 34,
              child: Text(
                lineNo?.toString() ?? '',
                textAlign: TextAlign.right,
                style: UiType.tabularStyle(11.5, color: c.textSubtle),
              ),
            ),
          ),
          const SizedBox(width: 8),
          SizedBox(
            width: 14,
            child: Text(
              prefix,
              style: UiType.tabularStyle(
                12,
                weight: FontWeight.w600,
                color: textColor,
              ),
            ),
          ),
          Expanded(
            child: Text(
              line.entry.text,
              style: UiType.tabularStyle(12, color: textColor),
            ),
          ),
        ],
      ),
    );
  }
}

class _UnifiedHunkLineRow extends StatelessWidget {
  const _UnifiedHunkLineRow({
    required this.line,
    required this.enabled,
    required this.onTapGutter,
  });

  final _ResolvedDiffLine line;
  final bool enabled;
  final ValueChanged<int> onTapGutter;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = switch (line.entry.kind) {
      DiffLineKind.added => c.doneBg,
      DiffLineKind.removed => c.errorBg,
      DiffLineKind.context => UiColors.transparent,
    };
    final prefix = switch (line.entry.kind) {
      DiffLineKind.added => '+',
      DiffLineKind.removed => '-',
      DiffLineKind.context => ' ',
    };
    final textColor = switch (line.entry.kind) {
      DiffLineKind.added => c.done,
      DiffLineKind.removed => c.error,
      DiffLineKind.context => c.textBody,
    };
    final targetLine = line.newNo ?? line.oldNo;

    return Container(
      color: bg,
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          InkWell(
            onTap: enabled && targetLine != null
                ? () => onTapGutter(targetLine)
                : null,
            child: SizedBox(
              width: 68,
              child: Text(
                '${line.oldNo?.toString() ?? ''} ${line.newNo?.toString() ?? ''}',
                style: UiType.tabularStyle(11.5, color: c.textSubtle),
              ),
            ),
          ),
          SizedBox(
            width: 16,
            child: Text(
              prefix,
              style: UiType.tabularStyle(
                12,
                weight: FontWeight.w600,
                color: textColor,
              ),
            ),
          ),
          Expanded(
            child: Text(
              line.entry.text,
              style: UiType.tabularStyle(12, color: textColor),
            ),
          ),
        ],
      ),
    );
  }
}

class _DiagnosticPillRow extends StatelessWidget {
  const _DiagnosticPillRow({required this.diagnostic});

  final DiffDiagnosticEntry diagnostic;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (tone, bg, fg) = switch (diagnostic.severity) {
      DiffDiagnosticSeverity.error => (TagTone.error, c.errorBg, c.error),
      DiffDiagnosticSeverity.warning => (
        TagTone.working,
        c.workingBg,
        c.working,
      ),
      DiffDiagnosticSeverity.info => (TagTone.accent, c.accentTint, c.accent),
    };
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: 12, vertical: 3),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(6),
        border: Border.all(color: fg.withValues(alpha: 0.35)),
      ),
      child: Row(
        children: [
          TagPill(label: diagnostic.code, tone: tone),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              diagnostic.message,
              style: UiType.textStyle(12, color: fg),
            ),
          ),
        ],
      ),
    );
  }
}

class _InlineCommentRow extends StatelessWidget {
  const _InlineCommentRow({required this.comment});

  final DiffCommentEntry comment;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: 12, vertical: 3),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: c.surfaceElevated,
        borderRadius: BorderRadius.circular(6),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(LucideIcons.messageSquare, size: 13, color: c.accent),
          const SizedBox(width: 6),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  '${comment.author} · line ${comment.lineNumber}',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 2),
                Text(
                  comment.body,
                  style: UiType.textStyle(12, color: c.textBody),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _InlineCommentComposer extends StatelessWidget {
  const _InlineCommentComposer({
    required this.lineNumber,
    required this.controller,
    required this.onSubmit,
  });

  final int lineNumber;
  final TextEditingController controller;
  final VoidCallback onSubmit;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: 12, vertical: 4),
      padding: const EdgeInsets.all(8),
      decoration: BoxDecoration(
        color: c.surfaceElevated,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: c.accentBorder),
      ),
      child: Row(
        children: [
          Expanded(
            child: TextField(
              controller: controller,
              decoration: InputDecoration(
                isDense: true,
                hintText: 'Add review comment on line $lineNumber...',
                border: InputBorder.none,
              ),
              style: UiType.textStyle(12, color: c.textStrong),
              onSubmitted: (_) => onSubmit(),
            ),
          ),
          const SizedBox(width: 8),
          InkWell(
            onTap: onSubmit,
            borderRadius: BorderRadius.circular(6),
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
              decoration: BoxDecoration(
                color: c.accent,
                borderRadius: BorderRadius.circular(6),
              ),
              child: Text(
                'Comment',
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w600,
                  color: c.onAccent,
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
