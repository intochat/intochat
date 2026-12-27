import 'package:intochat_os_flutter_shell/controls/display/ic_key_cap.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class DockPromptOption {
  const DockPromptOption({
    required this.id,
    required this.label,
    this.detail,
    this.isPrimary = false,
  });

  final String id;
  final String label;
  final String? detail;
  final bool isPrimary;
}

/// Keyboard-first docked prompt takeover (DESIGN.md §13.3).
/// Press 1..9 to choose an option, or Esc ("Chat about this") to return to composer.
final class IcPromptDock extends StatelessWidget {
  const IcPromptDock({
    super.key,
    required this.title,
    this.summary,
    required this.options,
    required this.onSelect,
    required this.onChatAboutThis,
  });

  final String title;
  final String? summary;
  final List<DockPromptOption> options;
  final ValueChanged<DockPromptOption> onSelect;
  final VoidCallback onChatAboutThis;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Focus(
      autofocus: true,
      onKeyEvent: (_, event) {
        if (event is! KeyDownEvent) return KeyEventResult.ignored;
        if (event.logicalKey == LogicalKeyboardKey.escape) {
          onChatAboutThis();
          return KeyEventResult.handled;
        }
        final label = event.logicalKey.keyLabel;
        final num = int.tryParse(label);
        if (num != null && num >= 1 && num <= options.length) {
          onSelect(options[num - 1]);
          return KeyEventResult.handled;
        }
        return KeyEventResult.ignored;
      },
      child: Container(
        padding: EdgeInsets.all(t.space.p16),
        decoration: BoxDecoration(
          color: t.colors.surfaceElevated,
          borderRadius: BorderRadius.circular(t.radii.cardV81),
          border: Border.all(color: t.colors.thinking, width: 1.5),
          boxShadow: t.elevation.md,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p10,
          children: [
            Text(
              'APPROVAL REQUIRED · PRESS 1–9',
              style: t.type.overline.copyWith(color: t.colors.thinking),
            ),
            Text(title, style: t.type.h3),
            if (summary != null && summary!.isNotEmpty)
              Text(summary!, style: t.type.bodyMuted),
            for (var i = 0; i < options.length && i < 9; i++)
              NakedButton(
                onPressed: () => onSelect(options[i]),
                builder: (_, state, _) => Container(
                  padding: EdgeInsets.symmetric(
                    horizontal: t.space.p12,
                    vertical: t.space.p8,
                  ),
                  decoration: BoxDecoration(
                    color: options[i].isPrimary
                        ? t.colors.accentSoft
                        : state.isHovered
                        ? t.colors.recessed
                        : const Color(0x00000000),
                    borderRadius: BorderRadius.circular(t.radii.controlV81),
                    border: Border.all(
                      color: options[i].isPrimary
                          ? t.colors.accent
                          : t.colors.border,
                    ),
                  ),
                  child: Row(
                    spacing: t.space.p10,
                    children: [
                      IcKeyCap(label: '${i + 1}'),
                      Expanded(
                        child: Text(
                          options[i].label,
                          style: t.type.controlLabel.copyWith(
                            color: options[i].isPrimary
                                ? t.colors.accent
                                : t.colors.ink,
                            fontWeight: options[i].isPrimary
                                ? FontWeight.w600
                                : FontWeight.w500,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            NakedButton(
              onPressed: onChatAboutThis,
              builder: (_, state, _) => Container(
                padding: EdgeInsets.symmetric(
                  horizontal: t.space.p12,
                  vertical: t.space.p8,
                ),
                decoration: BoxDecoration(
                  color: state.isHovered
                      ? t.colors.recessed
                      : const Color(0x00000000),
                  borderRadius: BorderRadius.circular(t.radii.button),
                ),
                child: Row(
                  spacing: t.space.p10,
                  children: [
                    const IcKeyCap(label: 'Esc'),
                    Text('Chat about this', style: t.type.bodyMuted),
                  ],
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
