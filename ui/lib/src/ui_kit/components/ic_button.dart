import 'package:flutter/material.dart';

import '../tokens/ic_theme.dart';

enum IcButtonTone { primary, secondary, ghost, danger }

/// Canonical UI Kit button backed directly by [IcTheme] (zero `mix` dependency).
class IcButton extends StatelessWidget {
  const IcButton({
    super.key,
    required this.label,
    required this.onPressed,
    this.icon,
    this.tone = IcButtonTone.primary,
    this.compact = false,
  });

  final String label;
  final VoidCallback? onPressed;
  final IconData? icon;
  final IcButtonTone tone;
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final height = compact ? t.controlHeight - 6 : t.controlHeight;
    final (bg, fg, border) = switch (tone) {
      IcButtonTone.primary => (t.accent, t.onAccent, Colors.transparent),
      IcButtonTone.secondary => (t.surface, t.strong, t.borderStrong),
      IcButtonTone.ghost => (Colors.transparent, t.body, Colors.transparent),
      IcButtonTone.danger => (t.error, t.onAccent, Colors.transparent),
    };

    return SizedBox(
      height: height,
      child: Material(
        color: onPressed == null ? bg.withValues(alpha: 0.45) : bg,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(t.radiusControl),
          side: BorderSide(color: border),
        ),
        child: InkWell(
          onTap: onPressed,
          borderRadius: BorderRadius.circular(t.radiusControl),
          child: Padding(
            padding: EdgeInsets.symmetric(horizontal: compact ? 10 : 14),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                if (icon != null) ...[
                  Icon(icon, size: 15, color: fg),
                  const SizedBox(width: 6),
                ],
                Text(
                  label,
                  style: TextStyle(
                    color: fg,
                    fontSize: compact ? 12 : 13,
                    fontWeight: FontWeight.w500,
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
