import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../core/design/ic_glyph.dart';
import '../../core/design/ic_theme.dart';
import '../../core/window/desktop_window_service.dart';

final class FloatingCompanionScreen extends StatelessWidget {
  const FloatingCompanionScreen({
    super.key,
    this.windowService,
    this.status = 'Ready',
    this.onTap,
  });

  final DesktopWindowService? windowService;
  final String status;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final service = windowService ?? DesktopWindowService();
    return ColoredBox(
      color: const Color(0x00000000),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 140, maxHeight: 156),
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: GestureDetector(
              onPanStart: (_) => unawaited(service.startOrbDrag()),
              child: NakedButton(
                onPressed: onTap ?? () => unawaited(service.focusMainWindow()),
                builder: (_, state, _) => AnimatedScale(
                  scale: state.isPressed ? 0.96 : 1.0,
                  duration: t.motion.micro,
                  child: Container(
                    width: 132,
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 12,
                    ),
                    decoration: BoxDecoration(
                      color: t.colors.surface,
                      borderRadius: BorderRadius.circular(22),
                      border: Border.all(
                        color: state.isHovered
                            ? t.colors.accent
                            : t.colors.borderStrong,
                      ),
                    ),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      spacing: 6,
                      children: [
                        const IcGlyph(kind: IcGlyphKind.inoCompanion, size: 52),
                        Text(
                          'Ino',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: t.type.h3,
                        ),
                        Text(
                          status,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: t.type.caption.copyWith(color: t.colors.done),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
