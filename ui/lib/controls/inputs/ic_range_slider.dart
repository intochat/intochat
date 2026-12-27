import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcRangeSlider extends StatefulWidget {
  const IcRangeSlider({
    super.key,
    this.label,
    required this.start,
    required this.end,
    required this.min,
    required this.max,
    this.step = 1,
    this.prefix,
    this.unit,
    this.onChanged,
  });

  final String? label;
  final String? prefix;
  final String? unit;
  final double start;
  final double end;
  final double min;
  final double max;
  final double step;
  final ValueChanged<(double, double)>? onChanged;

  @override
  State<IcRangeSlider> createState() => _IcRangeSliderState();
}

final class _IcRangeSliderState extends State<IcRangeSlider> {
  bool _hovered = false;
  bool _focused = false;

  double _snap(double raw) {
    final c = raw.clamp(widget.min, widget.max);
    return widget.step <= 0
        ? c
        : (widget.min + ((c - widget.min) / widget.step).round() * widget.step)
              .clamp(widget.min, widget.max);
  }

  String _fmt(double v) =>
      '${widget.prefix ?? ''}${v.toStringAsFixed(widget.step < 1 ? 1 : 0)}${widget.unit ?? ''}';

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final span = math.max(0.0001, widget.max - widget.min);
    final fStart = ((widget.start - widget.min) / span).clamp(0.0, 1.0);
    final fEnd = ((widget.end - widget.min) / span).clamp(fStart, 1.0);
    final active = widget.onChanged != null;

    return FocusableActionDetector(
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
              if (widget.label != null && widget.label!.isNotEmpty)
                Expanded(
                  child: Text(
                    widget.label!,
                    style: t.type.codeInline.copyWith(
                      fontSize: 11,
                      color: t.colors.inkMuted,
                    ),
                  ),
                ),
              Text(
                '${_fmt(widget.start)} — ${_fmt(widget.end)}',
                style: t.type.codeInline.copyWith(
                  fontSize: 11,
                  fontWeight: FontWeight.w600,
                  color: t.colors.ink,
                ),
              ),
            ],
          ),
          LayoutBuilder(
            builder: (_, constraints) {
              final width = math.max(1.0, constraints.maxWidth);
              void updateAt(double dx) {
                if (!active) return;
                final v = _snap(
                  widget.min + (dx / width).clamp(0.0, 1.0) * span,
                );
                widget.onChanged!(
                  (v - widget.start).abs() <= (v - widget.end).abs()
                      ? (math.min(v, widget.end), widget.end)
                      : (widget.start, math.max(v, widget.start)),
                );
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
                          color: t.colors.border,
                          borderRadius: BorderRadius.circular(t.radii.pill),
                        ),
                      ),
                      Positioned(
                        left: width * fStart,
                        width: math.max(0, width * (fEnd - fStart)),
                        child: Container(
                          height: 4,
                          decoration: BoxDecoration(
                            color: t.colors.accent,
                            borderRadius: BorderRadius.circular(t.radii.pill),
                          ),
                        ),
                      ),
                      for (final f in [fStart, fEnd])
                        Positioned(
                          left: (width - 14) * f,
                          child: AnimatedContainer(
                            duration: t.motion.micro,
                            width: 14,
                            height: 14,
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
    );
  }
}
