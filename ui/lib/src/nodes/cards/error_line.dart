import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/src/primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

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

  final String? action;

  final bool working;

  final String when;
}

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
