// Ported from the design prototype (E:\intochat\design, packages/ui). Copied, not depended on.
import 'package:flutter/widgets.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Focused composer surface (`DESIGN.md §13.3` / `§14.8`): `UiRadius.panel`,
/// `surfaceCard`, `accent` border and `ring` spread shadow while focused.
class UiComposerFrame extends StatelessWidget {
  const UiComposerFrame({
    super.key,
    required this.focused,
    required this.child,
    this.padding = const EdgeInsets.all(8),
  });

  final bool focused;
  final Widget child;
  final EdgeInsetsGeometry padding;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return AnimatedContainer(
      duration: UiMotionTokens.fast,
      padding: padding,
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.panel),
        border: Border.all(
          color: focused ? c.accent : c.borderInput,
          width: focused ? 1.5 : 1,
        ),
        boxShadow: [
          if (focused) BoxShadow(color: c.ring, spreadRadius: 3),
          ...UiShadows.lg(c),
        ],
      ),
      child: child,
    );
  }
}
