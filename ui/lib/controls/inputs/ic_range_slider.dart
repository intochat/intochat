import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/inputs/ic_slider_keyboard.dart';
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
    this.semanticsId,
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
  final String? semanticsId;
  final ValueChanged<(double, double)>? onChanged;

  @override
  State<IcRangeSlider> createState() => _IcRangeSliderState();
}

final class _IcRangeSliderState extends State<IcRangeSlider> {
  bool _startHovered = false;
  bool _startFocused = false;
  bool _endHovered = false;
  bool _endFocused = false;

  double _snap(double raw, {double? clampMin, double? clampMax}) =>
      icSliderSnap(
        raw: raw,
        min: widget.min,
        max: widget.max,
        step: widget.step,
        clampMin: clampMin,
        clampMax: clampMax,
      );

  String _fmt(double v) =>
      '${widget.prefix ?? ''}${v.toStringAsFixed(widget.step < 1 ? 1 : 0)}${widget.unit ?? ''}';

  Widget _buildThumb({
    required IcThemeData t,
    required double left,
    required bool active,
    required bool highlighted,
    required String label,
    required String? semanticsId,
    required double value,
    required double clampMin,
    required double clampMax,
    required ValueChanged<double>? onThumbChanged,
    required ValueChanged<bool> onFocusHighlight,
    required ValueChanged<bool> onHoverHighlight,
  }) {
    final effectiveStep = icSliderEffectiveStep(
      min: widget.min,
      max: widget.max,
      step: widget.step,
    );
    final increased = _snap(
      value + effectiveStep,
      clampMin: clampMin,
      clampMax: clampMax,
    );
    final decreased = _snap(
      value - effectiveStep,
      clampMin: clampMin,
      clampMax: clampMax,
    );

    return Positioned(
      left: left,
      child: Semantics(
        identifier: semanticsId,
        slider: true,
        enabled: active,
        label: label,
        value: _fmt(value),
        increasedValue: active ? _fmt(increased) : null,
        decreasedValue: active ? _fmt(decreased) : null,
        onIncrease: active && onThumbChanged != null
            ? () {
                if (increased != value) onThumbChanged(increased);
              }
            : null,
        onDecrease: active && onThumbChanged != null
            ? () {
                if (decreased != value) onThumbChanged(decreased);
              }
            : null,
        child: FocusableActionDetector(
          enabled: active,
          shortcuts: icSliderShortcuts,
          actions: icSliderActions(
            enabled: active,
            value: value,
            min: widget.min,
            max: widget.max,
            step: widget.step,
            clampMin: clampMin,
            clampMax: clampMax,
            onChanged: onThumbChanged,
          ),
          onShowFocusHighlight: onFocusHighlight,
          onShowHoverHighlight: onHoverHighlight,
          child: AnimatedContainer(
            duration: t.motion.micro,
            width: 14,
            height: 14,
            decoration: BoxDecoration(
              color: t.colors.surface,
              shape: BoxShape.circle,
              border: Border.all(color: t.colors.accent, width: 2),
              boxShadow: highlighted ? t.focusRing : const [],
            ),
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final span = math.max(0.0001, widget.max - widget.min);
    final fStart = ((widget.start - widget.min) / span).clamp(0.0, 1.0);
    final fEnd = ((widget.end - widget.min) / span).clamp(fStart, 1.0);
    final active = widget.onChanged != null;
    final baseLabel = (widget.label != null && widget.label!.isNotEmpty)
        ? widget.label!
        : 'Range';

    return Column(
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
              final v = _snap(widget.min + (dx / width).clamp(0.0, 1.0) * span);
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
                    _buildThumb(
                      t: t,
                      left: (width - 14) * fStart,
                      active: active,
                      highlighted: _startHovered || _startFocused,
                      label: '$baseLabel start',
                      semanticsId: widget.semanticsId != null
                          ? '${widget.semanticsId}:start'
                          : null,
                      value: widget.start,
                      clampMin: widget.min,
                      clampMax: widget.end,
                      onThumbChanged: active
                          ? (v) => widget.onChanged!((v, widget.end))
                          : null,
                      onFocusHighlight: (f) =>
                          setState(() => _startFocused = f),
                      onHoverHighlight: (h) =>
                          setState(() => _startHovered = h),
                    ),
                    _buildThumb(
                      t: t,
                      left: (width - 14) * fEnd,
                      active: active,
                      highlighted: _endHovered || _endFocused,
                      label: '$baseLabel end',
                      semanticsId: widget.semanticsId != null
                          ? '${widget.semanticsId}:end'
                          : null,
                      value: widget.end,
                      clampMin: widget.start,
                      clampMax: widget.max,
                      onThumbChanged: active
                          ? (v) => widget.onChanged!((widget.start, v))
                          : null,
                      onFocusHighlight: (f) => setState(() => _endFocused = f),
                      onHoverHighlight: (h) => setState(() => _endHovered = h),
                    ),
                  ],
                ),
              ),
            );
          },
        ),
      ],
    );
  }
}
