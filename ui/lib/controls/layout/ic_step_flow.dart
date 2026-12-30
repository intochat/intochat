import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_avatar.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Full-stage macOS-style multi-step Setup Assistant / Wizard container.
/// Matches FigCraft Page 21 (`Root21_Day0Onboarding`) geometry and tokens.
final class IcStepFlow extends StatelessWidget {
  const IcStepFlow({
    super.key,
    required this.currentStep,
    required this.totalSteps,
    required this.content,
    this.brandLabel = 'IntoChat',
    this.brandMonogram = 'IC|',
    this.stepLabel,
    this.footerNote,
    this.maxContentWidth = 820,
    this.topAction,
    this.backAction,
    this.nextAction,
  });

  final int currentStep;
  final int totalSteps;
  final Widget content;
  final String brandLabel;
  final String brandMonogram;
  final String? stepLabel;
  final String? footerNote;
  final double maxContentWidth;
  final Widget? topAction;
  final Widget? backAction;
  final Widget? nextAction;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final total = totalSteps < 1 ? 1 : totalSteps;
    final step = currentStep.clamp(1, total);
    final pillText = (stepLabel != null && stepLabel!.isNotEmpty)
        ? stepLabel!
        : 'Step $step of $total';

    return ColoredBox(
      color: t.colors.canvas,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 60,
            padding: const EdgeInsets.symmetric(horizontal: 24),
            decoration: BoxDecoration(
              border: Border(bottom: BorderSide(color: t.colors.border)),
            ),
            child: Stack(
              alignment: Alignment.center,
              children: [
                Align(
                  alignment: Alignment.centerLeft,
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    spacing: 8,
                    children: [
                      IcBrandAvatar(monogram: brandMonogram, size: 26),
                      Text(brandLabel, style: t.type.bodyStrong),
                    ],
                  ),
                ),
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 14,
                    vertical: 6,
                  ),
                  decoration: BoxDecoration(
                    color: step == total
                        ? t.colors.done.withValues(alpha: 0.14)
                        : t.colors.recessed,
                    borderRadius: BorderRadius.circular(t.radii.pill),
                    border: Border.all(
                      color: step == total
                          ? t.colors.done.withValues(alpha: 0.35)
                          : t.colors.border,
                    ),
                  ),
                  child: Text(
                    pillText,
                    style: t.type.caption.copyWith(
                      color: step == total ? t.colors.done : t.colors.inkMuted,
                      fontWeight: FontWeight.w500,
                    ),
                  ),
                ),
                if (topAction != null)
                  Align(alignment: Alignment.centerRight, child: topAction!),
              ],
            ),
          ),
          Expanded(
            child: LayoutBuilder(
              builder: (_, constraints) {
                final minH = constraints.maxHeight.isFinite
                    ? constraints.maxHeight
                    : 520.0;
                return SingleChildScrollView(
                  child: ConstrainedBox(
                    constraints: BoxConstraints(minHeight: minH),
                    child: Center(
                      child: ConstrainedBox(
                        constraints: BoxConstraints(maxWidth: maxContentWidth),
                        child: Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 28,
                            vertical: 24,
                          ),
                          child: content,
                        ),
                      ),
                    ),
                  ),
                );
              },
            ),
          ),
          Container(
            height: 68,
            padding: const EdgeInsets.symmetric(horizontal: 24),
            decoration: BoxDecoration(
              border: Border(top: BorderSide(color: t.colors.border)),
            ),
            child: Stack(
              alignment: Alignment.center,
              children: [
                Align(
                  alignment: Alignment.centerLeft,
                  child:
                      backAction ??
                      (footerNote != null && footerNote!.isNotEmpty
                          ? Text(footerNote!, style: t.type.caption)
                          : const SizedBox.shrink()),
                ),
                Row(
                  mainAxisSize: MainAxisSize.min,
                  spacing: 6,
                  children: [
                    for (var i = 1; i <= total; i++)
                      AnimatedContainer(
                        duration: const Duration(milliseconds: 180),
                        width: i == step ? 24 : 6,
                        height: 6,
                        decoration: BoxDecoration(
                          color: i == step
                              ? t.colors.accent
                              : i < step
                              ? t.colors.accent.withValues(alpha: 0.45)
                              : t.colors.borderStrong,
                          borderRadius: BorderRadius.circular(t.radii.pill),
                        ),
                      ),
                  ],
                ),
                if (nextAction != null)
                  Align(alignment: Alignment.centerRight, child: nextAction!),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
