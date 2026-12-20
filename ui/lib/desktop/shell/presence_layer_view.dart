part of 'presence_layer.dart';

extension _PresenceLayerView on PresenceLayerState {
  Widget _buildPresence(BuildContext context) {
    if (!widget.enabled) return const SizedBox.shrink();
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final action = _presence?.focus?.action;
    return LayoutBuilder(
      builder: (context, constraints) {
        _size = constraints.biggest;
        final ring = _ring;
        return Stack(
          clipBehavior: Clip.none,
          children: [
            if (ring != null)
              Positioned.fill(
                child: IgnorePointer(
                  child: CustomPaint(
                    painter: _HighlightRingPainter(
                      rect: ring,
                      tone: _tone,
                      warnColor: c.working,
                      errorColor: c.error,
                      infoColor: c.accent,
                    ),
                  ),
                ),
              ),
            if (ring != null && action != null)
              for (final (i, edge) in PresenceLayerState._edges(ring).indexed)
                Positioned.fromRect(
                  rect: edge,
                  child: GestureDetector(
                    key: ValueKey('presence-ring-$i'),
                    behavior: HitTestBehavior.opaque,
                    onTap: () => widget.onAction(action),
                  ),
                ),
            ValueListenableBuilder<Offset?>(
              valueListenable: _center,
              builder: (context, center, _) => center == null
                  ? const SizedBox.shrink()
                  : Positioned(
                      left: center.dx - PresenceLayerState.sphereRadius,
                      top: center.dy - PresenceLayerState.sphereRadius,
                      width: PresenceLayerState.sphereRadius * 2,
                      height: PresenceLayerState.sphereRadius * 2,
                      child: Semantics(
                        button: true,
                        label: _holdingToTalk
                            ? 'Ino, listening'
                            : 'Ino, ${state.name}',
                        child: Tooltip(
                          message: _holdingToTalk
                              ? 'Listening… release to send'
                              : 'Ask Ino (click to open · hold to talk)',
                          child: GestureDetector(
                            key: const ValueKey('presence-sphere'),
                            behavior: HitTestBehavior.opaque,
                            onTap: widget.onOpenIno,
                            onLongPressStart: (_) {
                              _rebuild(() => _holdingToTalk = true);
                              widget.onHoldToTalkChanged?.call(true);
                            },
                            onLongPressEnd: (_) {
                              _rebuild(() => _holdingToTalk = false);
                              widget.onHoldToTalkChanged?.call(false);
                            },
                            onLongPressCancel: () {
                              if (_holdingToTalk) {
                                _rebuild(() => _holdingToTalk = false);
                                widget.onHoldToTalkChanged?.call(false);
                              }
                            },
                            child: LivingMascot(
                              state: _holdingToTalk
                                  ? PresenceState.searching
                                  : state,
                              size: PresenceLayerState.sphereRadius * 2,
                            ),
                          ),
                        ),
                      ),
                    ),
            ),
            if (_toast case final toast?)
              Positioned(
                left: 0,
                right: 0,
                bottom: tokens.osBarHeight + 36,
                child: IgnorePointer(
                  child: Center(
                    child: DecoratedBox(
                      key: const ValueKey('presence-toast'),
                      decoration: BoxDecoration(
                        color: c.isDark ? c.surfaceCard : c.surfaceInk,
                        borderRadius: BorderRadius.circular(tokens.button),
                        border: c.isDark
                            ? Border.all(color: c.borderHairline)
                            : null,
                        boxShadow: UiShadows.lg(c),
                      ),
                      child: Padding(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 14,
                          vertical: 8,
                        ),
                        child: Text(
                          toast,
                          style: UiType.textStyle(
                            13,
                            weight: FontWeight.w500,
                            color: c.isDark ? c.textStrong : c.onInk,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ),
          ],
        );
      },
    );
  }
}

final class _HighlightRingPainter extends CustomPainter {
  const _HighlightRingPainter({
    required this.rect,
    required this.tone,
    required this.warnColor,
    required this.errorColor,
    required this.infoColor,
  });

  final Rect rect;
  final FocusTone tone;
  final Color warnColor;
  final Color errorColor;
  final Color infoColor;

  @override
  void paint(Canvas canvas, Size size) {
    final color = switch (tone.name) {
      'warn' || 'warning' || 'attention' => warnColor,
      'danger' || 'error' => errorColor,
      _ => infoColor,
    };
    final rrect = RRect.fromRectAndRadius(
      rect.inflate(4),
      const Radius.circular(10),
    );
    final paint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = 2.0;
    canvas.drawRRect(rrect, paint);
  }

  @override
  bool shouldRepaint(_HighlightRingPainter oldDelegate) =>
      oldDelegate.rect != rect ||
      oldDelegate.tone != tone ||
      oldDelegate.warnColor != warnColor ||
      oldDelegate.errorColor != errorColor ||
      oldDelegate.infoColor != infoColor;
}
