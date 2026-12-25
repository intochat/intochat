import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

Widget buildCardFrame({
  required BuildContext context,
  required Key cardKey,
  required Map<ShortcutActivator, VoidCallback> bindings,
  required bool autofocus,
  required Widget child,
}) {
  final c = UiColors.of(context);
  return CallbackShortcuts(
    bindings: bindings,
    child: Focus(
      autofocus: autofocus,
      child: Container(
        key: cardKey,
        padding: const EdgeInsets.all(12),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(UiRadius.card),
          border: Border.all(color: c.borderHairline),
        ),
        child: child,
      ),
    ),
  );
}

class ChatChangePreviewCard extends StatelessWidget {
  const ChatChangePreviewCard({
    super.key,
    required this.title,
    this.filePath,
    this.diffLines = const [],
    this.onApply,
    this.onReject,
    this.autofocus = false,
  });

  final String title;
  final String? filePath;
  final List<String> diffLines;
  final VoidCallback? onApply;
  final VoidCallback? onReject;
  final bool autofocus;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-change-preview-card'),
      autofocus: autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter): () => onApply?.call(),
        const SingleActivator(LogicalKeyboardKey.escape): () => onReject?.call(),
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(LucideIcons.fileDiff, size: 14, color: c.accent),
              const SizedBox(width: 6),
              Expanded(
                child: Text(
                  title,
                  style: UiType.textStyle(13, weight: FontWeight.w600, color: c.textStrong),
                ),
              ),
            ],
          ),
          if (filePath != null && filePath!.isNotEmpty) ...[
            const SizedBox(height: 4),
            Text(filePath!, style: UiType.textStyle(11, color: c.textMuted)),
          ],
          if (diffLines.isNotEmpty) ...[
            const SizedBox(height: 8),
            Container(
              padding: const EdgeInsets.all(8),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(UiRadius.input),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  for (final line in diffLines)
                    Container(
                      padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 1),
                      color: line.startsWith('+')
                          ? c.doneBg
                          : line.startsWith('-')
                          ? c.errorBg
                          : UiColors.transparent,
                      child: Text(
                        line,
                        style: UiType.textStyle(
                          12,
                          color: line.startsWith('+')
                              ? c.done
                              : line.startsWith('-')
                              ? c.error
                              : c.textBody,
                        ),
                      ),
                    ),
                ],
              ),
            ),
          ],
          if (onApply != null || onReject != null) ...[
            const SizedBox(height: 10),
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              children: [
                if (onReject != null)
                  TextButton(
                    key: const ValueKey('chat-change-reject-btn'),
                    onPressed: onReject,
                    child: Text('Reject', style: UiType.textStyle(12, color: c.textMuted)),
                  ),
                if (onApply != null)
                  FilledButton(
                    key: const ValueKey('chat-change-apply-btn'),
                    onPressed: onApply,
                    child: Text('Apply', style: UiType.textStyle(12, weight: FontWeight.w600, color: c.surfacePage)),
                  ),
              ],
            ),
          ],
        ],
      ),
    );
  }
}

class ChatTablePreviewCard extends StatefulWidget {
  const ChatTablePreviewCard({
    super.key,
    required this.title,
    required this.columns,
    required this.rows,
    this.onSelectRow,
    this.autofocus = false,
  });

  final String title;
  final List<String> columns;
  final List<List<String>> rows;
  final ValueChanged<int>? onSelectRow;
  final bool autofocus;

  @override
  State<ChatTablePreviewCard> createState() => _ChatTablePreviewCardState();
}

class _ChatTablePreviewCardState extends State<ChatTablePreviewCard> {
  int _selectedRow = 0;

  void _move(int delta) {
    if (widget.rows.isEmpty) return;
    setState(() => _selectedRow = (_selectedRow + delta).clamp(0, widget.rows.length - 1));
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-table-preview-card'),
      autofocus: widget.autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.arrowDown): () => _move(1),
        const SingleActivator(LogicalKeyboardKey.arrowUp): () => _move(-1),
        const SingleActivator(LogicalKeyboardKey.enter): () {
          if (widget.rows.isNotEmpty) widget.onSelectRow?.call(_selectedRow);
        },
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(LucideIcons.table, size: 14, color: c.accent),
              const SizedBox(width: 6),
              Text(widget.title, style: UiType.textStyle(13, weight: FontWeight.w600, color: c.textStrong)),
            ],
          ),
          const SizedBox(height: 8),
          Row(
            children: [
              for (final col in widget.columns)
                Expanded(child: Text(col, style: UiType.textStyle(11, weight: FontWeight.w600, color: c.textMuted))),
            ],
          ),
          const SizedBox(height: 4),
          for (var i = 0; i < widget.rows.length; i++)
            GestureDetector(
              key: ValueKey('chat-table-row-$i'),
              onTap: () {
                setState(() => _selectedRow = i);
                widget.onSelectRow?.call(i);
              },
              child: Container(
                padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 5),
                decoration: BoxDecoration(
                  color: i == _selectedRow ? c.accentTint : UiColors.transparent,
                  borderRadius: BorderRadius.circular(6),
                ),
                child: Row(
                  children: [
                    for (final cell in widget.rows[i])
                      Expanded(child: Text(cell, style: UiType.textStyle(12, color: c.textStrong))),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}

class ChatChartCard extends StatefulWidget {
  const ChatChartCard({
    super.key,
    required this.title,
    required this.series,
    this.unit,
    this.onSelectBar,
    this.autofocus = false,
  });

  final String title;
  final Map<String, double> series;
  final String? unit;
  final ValueChanged<String>? onSelectBar;
  final bool autofocus;

  @override
  State<ChatChartCard> createState() => _ChatChartCardState();
}

class _ChatChartCardState extends State<ChatChartCard> {
  int _selected = 0;

  void _move(int delta) {
    if (widget.series.isEmpty) return;
    setState(() => _selected = (_selected + delta).clamp(0, widget.series.length - 1));
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final entries = widget.series.entries.toList();
    final maxVal = entries.fold<double>(1.0, (m, e) => e.value > m ? e.value : m);
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-chart-card'),
      autofocus: widget.autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.arrowDown): () => _move(1),
        const SingleActivator(LogicalKeyboardKey.arrowUp): () => _move(-1),
        const SingleActivator(LogicalKeyboardKey.enter): () {
          if (entries.isNotEmpty) widget.onSelectBar?.call(entries[_selected].key);
        },
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(LucideIcons.chartBar, size: 14, color: c.accent),
              const SizedBox(width: 6),
              Text(widget.title, style: UiType.textStyle(13, weight: FontWeight.w600, color: c.textStrong)),
            ],
          ),
          const SizedBox(height: 8),
          for (var i = 0; i < entries.length; i++)
            GestureDetector(
              key: ValueKey('chat-chart-bar-$i'),
              onTap: () {
                setState(() => _selected = i);
                widget.onSelectBar?.call(entries[i].key);
              },
              child: Padding(
                padding: const EdgeInsets.only(bottom: 6),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: [
                        Text(
                          entries[i].key,
                          style: UiType.textStyle(
                            12,
                            weight: i == _selected ? FontWeight.w600 : FontWeight.w400,
                            color: c.textStrong,
                          ),
                        ),
                        Text(
                          '${entries[i].value.toStringAsFixed(0)}${widget.unit ?? ''}',
                          style: UiType.textStyle(11, color: c.textMuted),
                        ),
                      ],
                    ),
                    const SizedBox(height: 3),
                    ClipRRect(
                      borderRadius: BorderRadius.circular(4),
                      child: LinearProgressIndicator(
                        value: (entries[i].value / maxVal).clamp(0.0, 1.0),
                        minHeight: 6,
                        backgroundColor: c.surfaceSunk,
                        valueColor: AlwaysStoppedAnimation(i == _selected ? c.accent : c.done),
                      ),
                    ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}
