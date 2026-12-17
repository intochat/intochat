import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';

/// A single numbered option in [DockedPromptComposer].
@immutable
class DockedPromptOption {
  const DockedPromptOption({
    required this.id,
    required this.label,
    this.subtitle,
    this.isPrimary = false,
  });

  final String id;
  final String label;
  final String? subtitle;
  final bool isPrimary;
}

/// Compact banner shown above the chat composer when the user pressed `Esc`
/// to chat about a pending prompt (`DESIGN.md` §14.8).
class PromptWaitingBanner extends StatelessWidget {
  const PromptWaitingBanner({
    super.key,
    required this.title,
    required this.onResume,
  });

  final String title;
  final VoidCallback onResume;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return InkWell(
      key: const ValueKey('prompt-waiting-banner'),
      onTap: onResume,
      borderRadius: BorderRadius.circular(tokens.sm),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(tokens.sm),
          border: Border.all(color: c.borderHairline, width: 1),
        ),
        child: Row(
          children: [
            Icon(LucideIcons.circleHelp, size: 16, color: c.accent),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                title,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  13,
                  weight: FontWeight.w500,
                  color: c.textStrong,
                ),
              ),
            ),
            Text(
              '↑ to answer',
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.accent,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// Keyboard-first docked prompt (`DESIGN.md` §14.8):
/// - `1..9` selects and confirms the numbered option.
/// - `↑` / `↓` moves focus across options.
/// - `Enter` confirms the highlighted option.
/// - `Esc` defers to `"Chat about this"` (triggering [onDeferToChat]).
class DockedPromptComposer extends StatefulWidget {
  const DockedPromptComposer({
    super.key,
    required this.title,
    this.subtitle,
    required this.options,
    required this.onSelect,
    this.onDeferToChat,
  });

  final String title;
  final String? subtitle;
  final List<DockedPromptOption> options;
  final ValueChanged<DockedPromptOption> onSelect;
  final VoidCallback? onDeferToChat;

  @override
  State<DockedPromptComposer> createState() => _DockedPromptComposerState();
}

class _DockedPromptComposerState extends State<DockedPromptComposer> {
  int _focusedIndex = 0;

  void _move(int delta) {
    if (widget.options.isEmpty) return;
    setState(() {
      _focusedIndex = (_focusedIndex + delta) % widget.options.length;
      if (_focusedIndex < 0) _focusedIndex += widget.options.length;
    });
  }

  void _confirmIndex(int index) {
    if (index < 0 || index >= widget.options.length) return;
    widget.onSelect(widget.options[index]);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    final digitKeys = <LogicalKeyboardKey>[
      LogicalKeyboardKey.digit1,
      LogicalKeyboardKey.digit2,
      LogicalKeyboardKey.digit3,
      LogicalKeyboardKey.digit4,
      LogicalKeyboardKey.digit5,
      LogicalKeyboardKey.digit6,
      LogicalKeyboardKey.digit7,
      LogicalKeyboardKey.digit8,
      LogicalKeyboardKey.digit9,
    ];

    final bindings = <ShortcutActivator, VoidCallback>{
      const SingleActivator(LogicalKeyboardKey.arrowDown): () => _move(1),
      const SingleActivator(LogicalKeyboardKey.arrowUp): () => _move(-1),
      const SingleActivator(LogicalKeyboardKey.enter): () =>
          _confirmIndex(_focusedIndex),
      const SingleActivator(LogicalKeyboardKey.escape): () =>
          widget.onDeferToChat?.call(),
      for (var i = 0; i < digitKeys.length && i < widget.options.length; i++)
        SingleActivator(digitKeys[i]): () => _confirmIndex(i),
    };

    return CallbackShortcuts(
      bindings: bindings,
      child: Focus(
        autofocus: true,
        child: Container(
          key: const ValueKey('docked-prompt-composer'),
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline, width: 1),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                widget.title,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              if (widget.subtitle != null && widget.subtitle!.isNotEmpty) ...[
                const SizedBox(height: 4),
                Text(
                  widget.subtitle!,
                  style: UiType.textStyle(12.5, color: c.muted),
                ),
              ],
              const SizedBox(height: 10),
              for (var i = 0; i < widget.options.length; i++) ...[
                if (i > 0) const SizedBox(height: 6),
                InkWell(
                  key: ValueKey('docked-prompt-opt-${widget.options[i].id}'),
                  borderRadius: BorderRadius.circular(tokens.sm),
                  onTap: () => _confirmIndex(i),
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 10,
                      vertical: 8,
                    ),
                    decoration: BoxDecoration(
                      color: i == _focusedIndex
                          ? c.accentTint
                          : UiColors.transparent,
                      borderRadius: BorderRadius.circular(tokens.sm),
                      border: Border.all(
                        color: i == _focusedIndex ? c.accent : c.borderHairline,
                        width: i == _focusedIndex ? 1.5 : 1,
                      ),
                    ),
                    child: Row(
                      children: [
                        Container(
                          width: 22,
                          height: 22,
                          alignment: Alignment.center,
                          decoration: BoxDecoration(
                            color: c.surfaceSunk,
                            borderRadius: BorderRadius.circular(tokens.xs),
                            border: Border.all(color: c.borderInput),
                          ),
                          child: Text(
                            '${i + 1}',
                            style: UiType.textStyle(
                              12,
                              weight: FontWeight.w600,
                              color: c.textStrong,
                              tnum: true,
                            ),
                          ),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Text(
                            widget.options[i].label,
                            style: UiType.textStyle(
                              13.5,
                              color: c.textStrong,
                              weight: widget.options[i].isPrimary
                                  ? FontWeight.w600
                                  : FontWeight.w500,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ],
              if (widget.onDeferToChat != null) ...[
                const SizedBox(height: 8),
                Align(
                  alignment: Alignment.centerRight,
                  child: TextButton(
                    key: const ValueKey('docked-prompt-defer'),
                    onPressed: widget.onDeferToChat,
                    child: Text(
                      'Esc · Chat about this',
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w600,
                        color: c.accent,
                      ),
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
