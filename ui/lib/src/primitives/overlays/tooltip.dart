import 'dart:async';

import 'package:flutter/widgets.dart';

import '../../theme/colors/ui_colors.dart';

final class UiTooltip extends StatefulWidget {
  const UiTooltip({
    super.key,
    required this.message,
    required this.child,
    this.waitDuration = const Duration(milliseconds: 450),
    this.padding = const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
    this.decoration,
    this.textStyle,
  });

  final String message;
  final Widget child;
  final Duration waitDuration;
  final EdgeInsetsGeometry padding;
  final BoxDecoration? decoration;
  final TextStyle? textStyle;

  @override
  State<UiTooltip> createState() => _UiTooltipState();
}

final class _UiTooltipState extends State<UiTooltip> {
  final OverlayPortalController _controller = OverlayPortalController();
  final LayerLink _link = LayerLink();
  Timer? _timer;

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  void _scheduleShow() {
    if (widget.message.trim().isEmpty || Overlay.maybeOf(context) == null) {
      return;
    }
    _timer?.cancel();
    _timer = Timer(widget.waitDuration, () {
      if (mounted && Overlay.maybeOf(context) != null) {
        _controller.show();
      }
    });
  }

  void _hide() {
    _timer?.cancel();
    _timer = null;
    if (_controller.isShowing) {
      _controller.hide();
    }
  }

  @override
  Widget build(BuildContext context) {
    final trimmed = widget.message.trim();
    if (trimmed.isEmpty) {
      return widget.child;
    }
    final hasOverlay = Overlay.maybeOf(context) != null;
    final core = MouseRegion(
      onEnter: (_) => _scheduleShow(),
      onExit: (_) => _hide(),
      child: Semantics(tooltip: trimmed, child: widget.child),
    );
    if (!hasOverlay) {
      return core;
    }
    return CompositedTransformTarget(
      link: _link,
      child: OverlayPortal(
        controller: _controller,
        overlayChildBuilder: (_) => Positioned(
          left: 0,
          top: 0,
          child: CompositedTransformFollower(
            link: _link,
            showWhenUnlinked: false,
            targetAnchor: Alignment.bottomCenter,
            followerAnchor: Alignment.topCenter,
            offset: const Offset(0, 6),
            child: IgnorePointer(
              child: Container(
                padding: widget.padding,
                decoration:
                    widget.decoration ??
                    BoxDecoration(
                      color: UiColors.tooltipBg,
                      borderRadius: BorderRadius.circular(6),
                    ),
                child: DefaultTextStyle.merge(
                  style:
                      widget.textStyle ??
                      const TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.w500,
                        color: UiColors.white,
                        decoration: TextDecoration.none,
                      ),
                  child: Text(trimmed),
                ),
              ),
            ),
          ),
        ),
        child: core,
      ),
    );
  }
}
