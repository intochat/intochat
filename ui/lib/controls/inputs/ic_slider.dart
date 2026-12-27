import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcSlider extends StatefulWidget {
  const IcSlider({
    super.key,
    required this.label,
    required this.value,
    required this.min,
    required this.max,
    required this.onChanged,
    this.step = 1,
    this.enabled = true,
    this.semanticsId,
  });

  final String label;
  final double value;
  final double min;
  final double max;
  final double step;
  final bool enabled;
  final ValueChanged<double>? onChanged;
  final String? semanticsId;

  @override
  State<IcSlider> createState() => _IcSliderState();
}

final class _IcSliderState extends State<IcSlider> {
  bool _hovered = false;
  bool _focused = false;

  double _snap(double raw) {
    final clamped = raw.clamp(widget.min, widget.max);
    if (widget.step <= 0) return clamped;
    final steps = ((clamped - widget.min) / widget.step).round();
    return (widget.min + steps * widget.step).clamp(widget.min, widget.max);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final span = math.max(0.0001, widget.max - widget.min);
    final fraction = ((widget.value - widget.min) / span).clamp(0.0, 1.0);
    final active = widget.enabled && widget.onChanged != null;

    return Semantics(
      identifier: widget.semanticsId,
      slider: true,
      enabled: active,
      label: widget.label,
      value: widget.value.toStringAsFixed(widget.step < 1 ? 2 : 0),
      child: FocusableActionDetector(
        enabled: active,
        onShowFocusHighlight: (f) => setState(() => _focused = f),
        onShowHoverHighlight: (h) => setState(() => _hovered = h),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p6,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    widget.label,
                    style: t.type.caption.copyWith(color: t.colors.ink),
                  ),
                ),
                Text(
                  widget.value.toStringAsFixed(widget.step < 1 ? 2 : 0),
                  style: t.type.codeInline,
                ),
              ],
            ),
            LayoutBuilder(
              builder: (ctx, constraints) {
                final width = math.max(1.0, constraints.maxWidth);
                void updateAt(double dx) {
                  if (!active) return;
                  final ratio = (dx / width).clamp(0.0, 1.0);
                  widget.onChanged!(_snap(widget.min + ratio * span));
                }

                return GestureDetector(
                  onTapDown: (d) => updateAt(d.localPosition.dx),
                  onHorizontalDragUpdate: (d) => updateAt(d.localPosition.dx),
                  child: SizedBox(
                    height: 24,
                    child: Stack(
                      alignment: Alignment.centerLeft,
                      children: [
                        Container(
                          height: 4,
                          decoration: BoxDecoration(
                            color: t.colors.borderStrong,
                            borderRadius: BorderRadius.circular(t.radii.pill),
                          ),
                        ),
                        FractionallySizedBox(
                          widthFactor: fraction,
                          child: Container(
                            height: 4,
                            decoration: BoxDecoration(
                              color: t.colors.accent,
                              borderRadius: BorderRadius.circular(t.radii.pill),
                            ),
                          ),
                        ),
                        Positioned(
                          left: (width - 16) * fraction,
                          child: AnimatedContainer(
                            duration: t.motion.micro,
                            width: 16,
                            height: 16,
                            decoration: BoxDecoration(
                              color: t.colors.surface,
                              shape: BoxShape.circle,
                              border: Border.all(
                                color: t.colors.accent,
                                width: 2,
                              ),
                              boxShadow: (_hovered || _focused)
                                  ? t.focusRing
                                  : const [],
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                );
              },
            ),
          ],
        ),
      ),
    );
  }
}
