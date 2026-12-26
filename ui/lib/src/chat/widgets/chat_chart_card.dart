import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import 'interactive_chat_preview_cards.dart';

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
    if (widget.series.isEmpty) {
      return;
    }
    setState(
      () => _selected = (_selected + delta).clamp(0, widget.series.length - 1),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final entries = widget.series.entries.toList();
    final maxVal = entries.fold<double>(
      1.0,
      (m, e) => e.value > m ? e.value : m,
    );
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-chart-card'),
      autofocus: widget.autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.arrowDown): () => _move(1),
        const SingleActivator(LogicalKeyboardKey.arrowUp): () => _move(-1),
        const SingleActivator(LogicalKeyboardKey.enter): () {
          if (entries.isNotEmpty) {
            widget.onSelectBar?.call(entries[_selected].key);
          }
        },
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(LucideIcons.chartBar, size: 14, color: c.accent),
              const SizedBox(width: 6),
              Text(
                widget.title,
                style: UiType.textStyle(
                  13,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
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
                            weight: i == _selected
                                ? FontWeight.w600
                                : FontWeight.w400,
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
                        valueColor: AlwaysStoppedAnimation(
                          i == _selected ? c.accent : c.done,
                        ),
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
