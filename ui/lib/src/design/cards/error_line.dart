import 'package:flutter/widgets.dart';

import '../../primitives/button.dart';
import '../../primitives/display_primitives.dart';
import '../../theme/ui_colors.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';

/// One error Ino can show in a session, with what you can do about it.
class InoError {
  const InoError(
    this.key,
    this.icon,
    this.text, {
    this.action,
    this.working = false,
    this.when = '',
  });

  final String key;
  final IconData icon;
  final String text;

  /// The one thing to do next; null when there is nothing to do.
  final String? action;

  /// Ino is still trying (shows a spinner instead of the icon).
  final bool working;

  /// When it shows, for the copy deck.
  final String when;
}

/// An error in a session: one line that says what happened, what didn't, and
/// the one thing to do next. Ino is still trying when [InoError.working].
class ErrorLine extends StatelessWidget {
  const ErrorLine({
    super.key,
    required this.error,
    this.onAction,
    this.width = 560,
  });

  final InoError error;
  final VoidCallback? onAction;
  final double width;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final e = error;
    final fg = e.working ? c.working : c.error;
    return ConstrainedBox(
      constraints: BoxConstraints(maxWidth: width),
      child: Container(
        padding: const EdgeInsets.fromLTRB(14, 10, 10, 10),
        decoration: BoxDecoration(
          color: e.working ? c.workingBg : c.errorBg,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(color: fg.withValues(alpha: 0.35)),
        ),
        child: Row(
          children: [
            SizedBox(
              width: 18,
              child: e.working
                  ? const WorkingSpinner(size: 15)
                  : Icon(e.icon, size: 16, color: fg),
            ),
            const SizedBox(width: 10),
            Expanded(
              child: Padding(
                padding: const EdgeInsets.symmetric(vertical: 4),
                child: Text(
                  e.text,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w500,
                    color: c.textStrong,
                    height: 1.4,
                  ),
                ),
              ),
            ),
            if (e.action != null) ...[
              const SizedBox(width: 12),
              UiMixButton.preset(
                label: e.action!,
                style: UiMixButtonStyle.secondary,
                compact: true,
                onPressed: onAction,
              ),
            ],
          ],
        ),
      ),
    );
  }
}
