import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../generated/node_commands.dart';
import '../primitives/display_primitives.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_shadows.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import '../theme/wire_node_values.dart';
import 'node_context.dart';

/// Renders a [CodeDiffViewNode] with multi-file navigation, +/- hunks, Roslyn diagnostic pills,
/// review loop status, and inline comment submission.
Widget renderCodeDiffView(CodeDiffViewNode node, NodeContext ctx) =>
    DiffViewWidget(key: ValueKey('codeDiff:${node.key}'), node: node, ctx: ctx);

/// Interactive multi-file code diff & review loop widget backed by `control.codeDiff`.
class DiffViewWidget extends StatefulWidget {
  const DiffViewWidget({super.key, required this.node, required this.ctx});

  final CodeDiffViewNode node;
  final NodeContext ctx;

  @override
  State<DiffViewWidget> createState() => _DiffViewWidgetState();
}

class _DiffViewWidgetState extends State<DiffViewWidget> {
  String? _selectedPath;
  bool? _splitModeOverride;
  int? _commentingLine;
  final TextEditingController _commentController = TextEditingController();

  @override
  void initState() {
    super.initState();
    _selectedPath = widget.node.files.firstOrNull?.path;
  }

  @override
  void didUpdateWidget(covariant DiffViewWidget oldWidget) {
    super.didUpdateWidget(oldWidget);
    final files = widget.node.files;
    if (files.isEmpty) {
      _selectedPath = null;
    } else if (_selectedPath == null ||
        !files.any((f) => f.path == _selectedPath)) {
      _selectedPath = files.first.path;
      _commentingLine = null;
    }
  }

  @override
  void dispose() {
    _commentController.dispose();
    super.dispose();
  }

  Future<void> _submitComment(String filePath, int lineNumber) async {
    final text = _commentController.text.trim();
    if (text.isEmpty) return;
    _commentController.clear();
    setState(() {
      _commentingLine = null;
    });
    await actDiffAddInlineComment(
      widget.ctx,
      '.',
      filePath: filePath,
      lineNumber: lineNumber,
      author: '',
      body: text,
    );
  }

  @override
  Widget build(BuildContext context) {
    final props = CodeDiffProps.fromJson(widget.ctx.childProps);
    final enabled = props.isEnabled && widget.ctx.interactive;
    final splitMode = _splitModeOverride ?? props.splitMode;
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final files = widget.node.files;

    DiffFileEntry? activeFile;
    for (final file in files) {
      if (file.path == _selectedPath) {
        activeFile = file;
        break;
      }
    }
    activeFile ??= files.firstOrNull;

    var totalAdd = 0;
    var totalDel = 0;
    for (final f in files) {
      totalAdd += f.additions;
      totalDel += f.deletions;
    }

    return Semantics(
      container: true,
      explicitChildNodes: true,
      label: controlNameOf(props.automationName, props.title, widget.node.key),
      enabled: enabled,
      child: Container(
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(color: c.borderHairline),
          boxShadow: UiShadows.xs(c),
        ),
        clipBehavior: Clip.antiAlias,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: MainAxisSize.min,
          children: [
            _DiffHeader(
              title: props.title,
              fileCount: files.length,
              totalAdditions: totalAdd,
              totalDeletions: totalDel,
              reviewRound: widget.node.reviewRound,
              maxRounds: widget.node.maxRounds,
              verdict: widget.node.verdict,
              splitMode: splitMode,
              onToggleSplit: () =>
                  setState(() => _splitModeOverride = !splitMode),
            ),
            if (files.isEmpty)
              Padding(
                padding: const EdgeInsets.all(20),
                child: Text(
                  'No changed files in this diff.',
                  style: UiType.textStyle(12.5, color: c.textMuted),
                ),
              )
            else
              LayoutBuilder(
                builder: (context, constraints) {
                  final wide = constraints.maxWidth >= 680;
                  final fileList = _FileTreeList(
                    files: files,
                    selectedPath: activeFile?.path,
                    comments: widget.node.comments,
                    onSelect: (path) => setState(() {
                      _selectedPath = path;
                      _commentingLine = null;
                    }),
                  );
                  final diffBody = activeFile == null
                      ? const SizedBox.shrink()
                      : _FileHunksPane(
                          file: activeFile,
                          splitMode: splitMode,
                          enabled: enabled,
                          comments: [
                            for (final cm in widget.node.comments)
                              if (cm.filePath == activeFile.path) cm,
                          ],
                          commentingLine: _commentingLine,
                          commentController: _commentController,
                          onStartComment: (line) => setState(() {
                            _commentingLine = _commentingLine == line
                                ? null
                                : line;
                          }),
                          onSubmitComment: (line) =>
                              _submitComment(activeFile!.path, line),
                        );

                  if (wide) {
                    return Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Container(
                          width: 230,
                          decoration: BoxDecoration(
                            border: Border(
                              right: BorderSide(color: c.borderHairline),
                            ),
                          ),
                          child: fileList,
                        ),
                        Expanded(child: diffBody),
                      ],
                    );
                  }
                  return Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Container(
                        decoration: BoxDecoration(
                          border: Border(
                            bottom: BorderSide(color: c.borderHairline),
                          ),
                        ),
                        child: fileList,
                      ),
                      diffBody,
                    ],
                  );
                },
              ),
          ],
        ),
      ),
    );
  }
}

class _DiffHeader extends StatelessWidget {
  const _DiffHeader({
    required this.title,
    required this.fileCount,
    required this.totalAdditions,
    required this.totalDeletions,
    required this.reviewRound,
    required this.maxRounds,
    required this.verdict,
    required this.splitMode,
    required this.onToggleSplit,
  });

  final String title;
  final int fileCount;
  final int totalAdditions;
  final int totalDeletions;
  final int reviewRound;
  final int maxRounds;
  final DiffVerdict verdict;
  final bool splitMode;
  final VoidCallback onToggleSplit;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final verdictLabel = switch (verdict) {
      DiffVerdict.passed => 'Passed',
      DiffVerdict.failed => 'Failed',
      DiffVerdict.pending => 'Pending',
    };
    final verdictTone = switch (verdict) {
      DiffVerdict.passed => TagTone.done,
      DiffVerdict.failed => TagTone.error,
      DiffVerdict.pending => TagTone.working,
    };

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surfaceElevated,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Wrap(
        spacing: 8,
        runSpacing: 6,
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          Wrap(
            spacing: 8,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Icon(LucideIcons.gitPullRequest, size: 15, color: c.accent),
              Text(
                title,
                style: UiType.textStyle(
                  13.5,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              TagPill(
                label: 'Review $reviewRound/$maxRounds $verdictLabel',
                tone: verdictTone,
                icon: switch (verdict) {
                  DiffVerdict.passed => LucideIcons.circleCheck,
                  DiffVerdict.failed => LucideIcons.circleAlert,
                  DiffVerdict.pending => LucideIcons.clock,
                },
              ),
              Text(
                '$fileCount file(s)',
                style: UiType.textStyle(12, color: c.textMuted, tnum: true),
              ),
              Text(
                '+$totalAdditions',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.done,
                  tnum: true,
                ),
              ),
              Text(
                '-$totalDeletions',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.error,
                  tnum: true,
                ),
              ),
            ],
          ),
          InkWell(
            borderRadius: BorderRadius.circular(6),
            onTap: onToggleSplit,
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(6),
                border: Border.all(color: c.borderHairline),
              ),
              child: Text(
                splitMode ? 'Split' : 'Unified',
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w500,
                  color: c.textBody,
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}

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
