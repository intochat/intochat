part of 'diff_view.dart';

class _FileTreeList extends StatelessWidget {
  const _FileTreeList({
    required this.files,
    required this.selectedPath,
    required this.comments,
    required this.onSelect,
  });

  final List<DiffFileEntry> files;
  final String? selectedPath;
  final List<DiffCommentEntry> comments;
  final ValueChanged<String> onSelect;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: MainAxisSize.min,
      children: [
        for (final file in files) ...[
          InkWell(
            onTap: () => onSelect(file.path),
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
              color: file.path == selectedPath
                  ? c.selectedOverlay
                  : UiColors.transparent,
              child: Row(
                children: [
                  _ChangeKindGlyph(kind: file.changeKind),
                  const SizedBox(width: 6),
                  Expanded(
                    child: Text(
                      file.path,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        12,
                        weight: file.path == selectedPath
                            ? FontWeight.w600
                            : FontWeight.w400,
                        color: file.path == selectedPath
                            ? c.textStrong
                            : c.textBody,
                      ),
                    ),
                  ),
                  if (file.diagnostics != null && file.diagnostics!.isNotEmpty)
                    Padding(
                      padding: const EdgeInsets.only(left: 4),
                      child: TagPill(
                        label: '${file.diagnostics!.length}',
                        tone: TagTone.working,
                      ),
                    ),
                ],
              ),
            ),
          ),
        ],
      ],
    );
  }
}

class _ChangeKindGlyph extends StatelessWidget {
  const _ChangeKindGlyph({required this.kind});

  final DiffFileChangeKind kind;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (code, color) = switch (kind) {
      DiffFileChangeKind.added => ('A', c.done),
      DiffFileChangeKind.deleted => ('D', c.error),
      DiffFileChangeKind.renamed => ('R', c.accent),
      DiffFileChangeKind.modified => ('M', c.working),
    };
    return Container(
      width: 18,
      height: 18,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.14),
        borderRadius: BorderRadius.circular(4),
      ),
      child: Text(
        code,
        style: UiType.textStyle(11.5, weight: FontWeight.w700, color: color),
      ),
    );
  }
}

class _FileHunksPane extends StatelessWidget {
  const _FileHunksPane({
    required this.file,
    required this.splitMode,
    required this.enabled,
    required this.comments,
    required this.commentingLine,
    required this.commentController,
    required this.onStartComment,
    required this.onSubmitComment,
  });

  final DiffFileEntry file;
  final bool splitMode;
  final bool enabled;
  final List<DiffCommentEntry> comments;
  final int? commentingLine;
  final TextEditingController commentController;
  final ValueChanged<int> onStartComment;
  final ValueChanged<int> onSubmitComment;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final diagnostics = file.diagnostics ?? const <DiffDiagnosticEntry>[];
    final shownDiagnostics = <int>{};
    final shownComments = <int>{};
    var shownComposer = false;

    List<Widget> buildAttachmentsForLines(List<int?> candidateLines) {
      final items = <Widget>[];
      final validLines = {for (final ln in candidateLines) ?ln};
      if (validLines.isEmpty) return items;

      for (var i = 0; i < diagnostics.length; i++) {
        if (!shownDiagnostics.contains(i) &&
            validLines.contains(diagnostics[i].lineNumber)) {
          shownDiagnostics.add(i);
          items.add(_DiagnosticPillRow(diagnostic: diagnostics[i]));
        }
      }
      for (var i = 0; i < comments.length; i++) {
        if (!shownComments.contains(i) &&
            validLines.contains(comments[i].lineNumber)) {
          shownComments.add(i);
          items.add(_InlineCommentRow(comment: comments[i]));
        }
      }
      if (!shownComposer &&
          commentingLine != null &&
          validLines.contains(commentingLine)) {
        shownComposer = true;
        items.add(
          _InlineCommentComposer(
            lineNumber: commentingLine!,
            controller: commentController,
            onSubmit: () => onSubmitComment(commentingLine!),
          ),
        );
      }
      return items;
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: MainAxisSize.min,
      children: [
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  file.path,
                  style: UiType.tabularStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              Text(
                '+${file.additions} -${file.deletions}',
                style: UiType.tabularStyle(11.5, color: c.textMuted),
              ),
            ],
          ),
        ),
        for (final hunk in file.hunks) ...[
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 4),
            color: c.surfaceElevated,
            child: Text(
              hunk.header,
              style: UiType.tabularStyle(11.5, color: c.textMuted),
            ),
          ),
          ...() {
            final resolved = _resolveHunkLines(hunk);
            if (splitMode) {
              final pairs = _pairSplitLines(resolved);
              return [
                for (final pair in pairs) ...[
                  _SplitHunkRow(
                    pair: pair,
                    enabled: enabled,
                    onTapGutter: onStartComment,
                  ),
                  ...buildAttachmentsForLines([
                    pair.right?.newNo,
                    if (pair.left?.entry.kind == DiffLineKind.removed)
                      pair.left?.oldNo,
                    if (pair.right == null) pair.left?.oldNo,
                  ]),
                ],
              ];
            }
            final newLinesInHunk = {for (final l in resolved) ?l.newNo};
            return [
              for (final line in resolved) ...[
                _UnifiedHunkLineRow(
                  line: line,
                  enabled: enabled,
                  onTapGutter: onStartComment,
                ),
                ...buildAttachmentsForLines([
                  if (line.entry.kind == DiffLineKind.removed &&
                      line.oldNo != null &&
                      newLinesInHunk.contains(line.oldNo))
                    null
                  else
                    line.newNo ?? line.oldNo,
                ]),
              ],
            ];
          }(),
        ],
      ],
    );
  }
}
