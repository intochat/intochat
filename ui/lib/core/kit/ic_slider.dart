import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import '../design/ic_theme.dart';

final class IcSlider extends StatelessWidget {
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

  double _snap(double raw) {
    final clamped = raw.clamp(min, max);
    if (step <= 0) return clamped;
    final steps = ((clamped - min) / step).round();
    return (min + steps * step).clamp(min, max);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final span = math.max(0.0001, max - min);
    final fraction = ((value - min) / span).clamp(0.0, 1.0);

    return Semantics(
      identifier: semanticsId,
      slider: true,
      enabled: enabled && onChanged != null,
      label: label,
      value: value.toStringAsFixed(step < 1 ? 2 : 0),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p6,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  label,
                  style: t.type.caption.copyWith(color: t.colors.ink),
                ),
              ),
              Text(
                value.toStringAsFixed(step < 1 ? 2 : 0),
                style: t.type.monoSmall,
              ),
            ],
          ),
          LayoutBuilder(
            builder: (ctx, constraints) {
              final width = math.max(1.0, constraints.maxWidth);
              void updateAt(double dx) {
                if (!enabled || onChanged == null) return;
                final ratio = (dx / width).clamp(0.0, 1.0);
                onChanged!(_snap(min + ratio * span));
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
                        child: Container(
                          width: 16,
                          height: 16,
                          decoration: BoxDecoration(
                            color: t.colors.surface,
                            shape: BoxShape.circle,
                            border: Border.all(
                              color: t.colors.accent,
                              width: 2,
                            ),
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
    );
  }
}
