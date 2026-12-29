import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/figcraft_tokens.g.dart' as fc;
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Floating desktop hover hint bubble + Semantics tooltip.
final class IcHoverHint extends StatefulWidget {
  const IcHoverHint({super.key, required this.message, required this.child});

  final String message;
  final Widget child;

  @override
  State<IcHoverHint> createState() => _IcHoverHintState();
}

final class _IcHoverHintState extends State<IcHoverHint> {
  final _link = LayerLink();
  final _portal = OverlayPortalController();
  Timer? _timer;

  void _onEnter() {
    _timer?.cancel();
    _timer = Timer(
      Duration(milliseconds: fc.IcFoundation.motionHintDelay.toInt()),
      () {
        if (mounted && !_portal.isShowing) {
          _portal.show();
        }
      },
    );
  }

  void _onExit() {
    _timer?.cancel();
    _timer = null;
    if (mounted && _portal.isShowing) {
      _portal.hide();
    }
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (widget.message.isEmpty) return widget.child;
    final t = IcTheme.of(context);
    if (Overlay.maybeOf(context) == null) {
      return Semantics(tooltip: widget.message, child: widget.child);
    }

    return Semantics(
      tooltip: widget.message,
      child: MouseRegion(
        onEnter: (_) => _onEnter(),
        onExit: (_) => _onExit(),
        child: CompositedTransformTarget(
          link: _link,
          child: OverlayPortal(
            controller: _portal,
            overlayChildBuilder: (_) => IgnorePointer(
              child: IcTheme(
                data: t,
                child: CompositedTransformFollower(
                  link: _link,
                  showWhenUnlinked: false,
                  targetAnchor: Alignment.bottomCenter,
                  followerAnchor: Alignment.topCenter,
                  offset: Offset(0, t.space.p6),
                  child: UnconstrainedBox(
                    child: Container(
                      constraints: const BoxConstraints(maxWidth: 260),
                      padding: EdgeInsets.symmetric(
                        horizontal: t.space.p8,
                        vertical: t.space.p4,
                      ),
                      decoration: BoxDecoration(
                        color: t.colors.surfaceInk,
                        borderRadius: BorderRadius.circular(t.radii.sm),
                        boxShadow: t.elevation.md,
                      ),
                      child: Text(
                        widget.message,
                        style: t.type.caption.copyWith(
                          color: t.colors.inkOnInk,
                        ),
                      ),
                    ),
                  ),
                ),
              ),
            ),
            child: widget.child,
          ),
        ),
      ),
    );
  }
}
