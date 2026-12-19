import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';

/// Certification and skill-mastery badge (`FigCraft` `Display/MasteryBadge`)
/// pairing mastery/inhibition state (`mastered`, `inhibited`, `evaluating`,
/// `pending`) with tabular `pass@1`, `ECE`, and `BDD` scenario counts.
final class UiMasteryBadge extends StatelessWidget {
  const UiMasteryBadge({
    super.key,
    required this.label,
    this.passRate = 0,
    this.ece = 0,
    this.state = 'pending',
    this.bddPassed = 0,
    this.bddTotal = 0,
    this.automationName,
  });

  final String label;
  final double passRate;
  final double ece;
  final String state;
  final int bddPassed;
  final int bddTotal;
  final String? automationName;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final normState = state.trim().toLowerCase();

    final (Color bg, Color fg, IconData icon) = switch (normState) {
      'mastered' ||
      'passed' ||
      'certified' => (c.doneBg, c.done, LucideIcons.circleCheck),
      'inhibited' ||
      'failed' ||
      'blocked' => (c.errorBg, c.error, LucideIcons.ban),
      'evaluating' ||
      'working' ||
      'running' => (c.workingBg, c.working, LucideIcons.activity),
      _ => (c.surfaceSunk, c.textMuted, LucideIcons.clock),
    };

    final passPct = '${(passRate.clamp(0.0, 1.0) * 100).round()}%';
    final eceText = ece.toStringAsFixed(2);
    final semantics = (automationName ?? '').trim().isNotEmpty
        ? automationName!.trim()
        : label;

    return Semantics(
      container: true,
      label: semantics,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.button),
          border: Border.all(color: c.borderHairline),
        ),
        child: Wrap(
          spacing: 8,
          runSpacing: 4,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            Container(
              height: 22,
              padding: const EdgeInsets.symmetric(horizontal: 8),
              decoration: BoxDecoration(
                color: bg,
                borderRadius: BorderRadius.circular(tokens.xs),
                border: Border.all(color: fg.withValues(alpha: 0.25)),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(icon, size: 12, color: fg),
                  const SizedBox(width: 4),
                  Text(
                    label,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: fg,
                      tnum: true,
                    ),
                  ),
                ],
              ),
            ),
            Text(
              'pass@1 $passPct',
              style: UiType.textStyle(
                12,
                weight: FontWeight.w500,
                color: c.textBody,
                tnum: true,
              ),
            ),
            Text(
              'ECE $eceText',
              style: UiType.textStyle(
                12,
                weight: FontWeight.w500,
                color: c.textMuted,
                tnum: true,
              ),
            ),
            if (bddTotal > 0)
              Text(
                'BDD $bddPassed/$bddTotal',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: bddPassed >= bddTotal ? c.done : c.textBody,
                  tnum: true,
                ),
              ),
          ],
        ),
      ),
    );
  }
}
