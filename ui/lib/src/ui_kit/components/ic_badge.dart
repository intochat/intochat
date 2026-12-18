import 'package:flutter/material.dart';

import '../tokens/ic_theme.dart';

enum IcBadgeTone { neutral, accent, done, working, error }

/// Canonical UI Kit status pill / badge backed directly by [IcTheme].
class IcBadge extends StatelessWidget {
  const IcBadge({
    super.key,
    required this.label,
    this.tone = IcBadgeTone.neutral,
    this.showDot = false,
  });

  final String label;
  final IcBadgeTone tone;
  final bool showDot;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final (fg, bg) = switch (tone) {
      IcBadgeTone.neutral => (t.muted, t.recessed),
      IcBadgeTone.accent => (t.accent, t.accentTint),
      IcBadgeTone.done => (t.done, t.done.withValues(alpha: 0.14)),
      IcBadgeTone.working => (t.working, t.working.withValues(alpha: 0.14)),
      IcBadgeTone.error => (t.error, t.error.withValues(alpha: 0.14)),
    };

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(t.radiusPill),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (showDot) ...[
            Container(
              width: 6,
              height: 6,
              decoration: BoxDecoration(color: fg, shape: BoxShape.circle),
            ),
            const SizedBox(width: 5),
          ],
          Text(
            label,
            style: TextStyle(
              color: fg,
              fontSize: 11.5,
              fontWeight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }
}
