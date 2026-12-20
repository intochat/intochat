import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../generated/node_commands.dart';
import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../wire/wire.dart';
import '../node_context.dart';

part 'diff_hunk_rows.dart';
part 'diff_view_panes.dart';
part 'diff_view_header.dart';
part 'diff_inline_rows.dart';

Widget renderCodeDiffView(CodeDiffViewNode node, NodeContext ctx) =>
    DiffViewWidget(key: ValueKey('codeDiff:${node.key}'), node: node, ctx: ctx);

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
