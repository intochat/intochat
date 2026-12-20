part of 'living_mascot.dart';

final class InoFlyingOrbOverlay extends StatefulWidget {
  const InoFlyingOrbOverlay({
    super.key,
    required this.position,
    this.state = PresenceState.idle,
    this.mascot = MascotId.ino,
    this.matchPersonalityFlavor = true,
    this.orbSize = 76,
    this.audioLevel = 0.0,
    this.statusText,
    this.onTap,
    this.onPositionChanged,
  });

  final Offset position;
  final PresenceState state;
  final MascotId mascot;
  final bool matchPersonalityFlavor;
  final double orbSize;
  final double audioLevel;
  final String? statusText;
  final VoidCallback? onTap;
  final ValueChanged<Offset>? onPositionChanged;

  @override
  State<InoFlyingOrbOverlay> createState() => _InoFlyingOrbOverlayState();
}

class _InoFlyingOrbOverlayState extends State<InoFlyingOrbOverlay> {
  late Offset _pos = widget.position;
  bool _dragging = false;

  @override
  void didUpdateWidget(covariant InoFlyingOrbOverlay oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!_dragging && oldWidget.position != widget.position) {
      _pos = widget.position;
    }
  }

  @override
  Widget build(BuildContext context) {
    final persona = InoPersonaState.fromPresence(widget.state);
    final halo = LivingMascot.personaColorFor(persona, mascot: widget.mascot);
    final label =
        widget.statusText ??
        LivingMascot.personaLabelFor(
          persona,
          mascot: widget.mascot,
          matchPersonalityFlavor: widget.matchPersonalityFlavor,
        );

    return LayoutBuilder(
      builder: (context, constraints) {
        final maxX = math.max(0.0, constraints.maxWidth - widget.orbSize);
        final maxY = math.max(0.0, constraints.maxHeight - widget.orbSize);
        final clampedX = _pos.dx.clamp(0.0, maxX);
        final clampedY = _pos.dy.clamp(0.0, maxY);

        return Stack(
          clipBehavior: Clip.none,
          children: [
            AnimatedPositioned(
              duration: _dragging
                  ? Duration.zero
                  : UiMotion.effectiveDuration(
                      context,
                      const Duration(milliseconds: 520),
                    ),
              curve: Curves.easeOutBack,
              left: clampedX,
              top: clampedY,
              child: GestureDetector(
                onPanStart: (_) => setState(() => _dragging = true),
                onPanUpdate: (details) {
                  setState(() {
                    _pos = Offset(
                      (_pos.dx + details.delta.dx).clamp(0.0, maxX),
                      (_pos.dy + details.delta.dy).clamp(0.0, maxY),
                    );
                  });
                },
                onPanEnd: (_) {
                  setState(() => _dragging = false);
                  widget.onPositionChanged?.call(_pos);
                },
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    LivingMascot(
                      state: widget.state,
                      mascot: widget.mascot,
                      matchPersonalityFlavor: widget.matchPersonalityFlavor,
                      size: widget.orbSize,
                      audioLevel: widget.audioLevel,
                      onTap: widget.onTap,
                    ),
                    const SizedBox(height: 8),
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 10,
                        vertical: 4,
                      ),
                      decoration: BoxDecoration(
                        color: OrbPalette.labelPillBg,
                        borderRadius: BorderRadius.circular(999),
                        border: Border.all(color: halo.withValues(alpha: 0.55)),
                      ),
                      child: Text(
                        label,
                        style: UiType.textStyle(
                          11.5,
                          color: UiColors.of(context).onInk,
                          weight: FontWeight.w600,
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ],
        );
      },
    );
  }
}
