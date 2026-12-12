import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../theme/colors/ui_colors.dart';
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
                child: ColoredBox(color: Colors.black.withValues(alpha: 0.36)),
              ),
            ),
            Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(
                  maxWidth: 520,
                  maxHeight: 640,
                ),
                child: Material(
                  color: c.surfaceCard,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(14),
                    side: BorderSide(color: c.borderHairline, width: 1),
                  ),
                  clipBehavior: Clip.antiAlias,
                  child: SingleChildScrollView(
                    padding: EdgeInsets.all(tokens.sheetPad),
                    child: activeSheet,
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
