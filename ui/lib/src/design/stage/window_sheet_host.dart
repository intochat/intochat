import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../primitives/core/transition_primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Window-scoped modal sheet host (`DESIGN.md` §10.10):
/// renders a centered `520px` flat Warm Paper/Ink sheet over a window-scoped
/// scrim, with `Esc` to dismiss.
class WindowSheetHost extends StatelessWidget {
  const WindowSheetHost({
    super.key,
    required this.child,
    this.sheet,
    this.onDismiss,
  });

  final Widget child;
  final Widget? sheet;
  final VoidCallback? onDismiss;

  @override
  Widget build(BuildContext context) {
    final activeSheet = sheet;
    if (activeSheet == null) return child;

    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.escape): () =>
            onDismiss?.call(),
      },
      child: Focus(
        autofocus: true,
        child: Stack(
          fit: StackFit.expand,
          children: [
            child,
            Positioned.fill(
              child: GestureDetector(
                behavior: HitTestBehavior.opaque,
                onTap: onDismiss,
                child: ColoredBox(color: c.scrim),
              ),
            ),
            Center(
              child: UiFadeThroughTransition(
                contentKey: activeSheet.key ?? activeSheet.runtimeType,
                child: ConstrainedBox(
                  constraints: const BoxConstraints(
                    maxWidth: 520,
                    maxHeight: 640,
                  ),
                  child: Container(
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: BorderRadius.circular(tokens.panel),
                      border: Border.all(color: c.borderHairline, width: 1),
                      boxShadow: UiShadows.xl(c),
                    ),
                    clipBehavior: Clip.antiAlias,
                    child: Material(
                      type: MaterialType.transparency,
                      child: SingleChildScrollView(
                        padding: EdgeInsets.all(tokens.sheetPad),
                        child: activeSheet,
                      ),
                    ),
                  ),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
