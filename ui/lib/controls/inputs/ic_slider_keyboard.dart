import 'dart:math' as math;

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

/// Keyboard adjustment operations supported by [IcSlider] and [IcRangeSlider]
/// for WCAG 2.2 SC 2.1.1 (Techniques G202 and G90).
enum IcSliderAdjustment {
  decrement,
  increment,
  pageDecrement,
  pageIncrement,
  toMin,
  toMax,
}

/// Intent dispatched by [icSliderShortcuts] to adjust a slider thumb via
/// keyboard.
final class IcSliderAdjustIntent extends Intent {
  const IcSliderAdjustIntent(this.adjustment);

  final IcSliderAdjustment adjustment;
}

/// Standard keyboard bindings for slider controls:
/// - `ArrowLeft` / `ArrowDown`: decrement by `step`
/// - `ArrowRight` / `ArrowUp`: increment by `step`
/// - `PageDown` / `PageUp`: decrement / increment by `10 * step` (or 10% span)
/// - `Home` / `End`: jump to `min` / `max`
const Map<ShortcutActivator, Intent> icSliderShortcuts = {
  SingleActivator(LogicalKeyboardKey.arrowLeft): IcSliderAdjustIntent(
    IcSliderAdjustment.decrement,
  ),
  SingleActivator(LogicalKeyboardKey.arrowDown): IcSliderAdjustIntent(
    IcSliderAdjustment.decrement,
  ),
  SingleActivator(LogicalKeyboardKey.arrowRight): IcSliderAdjustIntent(
    IcSliderAdjustment.increment,
  ),
  SingleActivator(LogicalKeyboardKey.arrowUp): IcSliderAdjustIntent(
    IcSliderAdjustment.increment,
  ),
  SingleActivator(LogicalKeyboardKey.pageDown): IcSliderAdjustIntent(
    IcSliderAdjustment.pageDecrement,
  ),
  SingleActivator(LogicalKeyboardKey.pageUp): IcSliderAdjustIntent(
    IcSliderAdjustment.pageIncrement,
  ),
  SingleActivator(LogicalKeyboardKey.home): IcSliderAdjustIntent(
    IcSliderAdjustment.toMin,
  ),
  SingleActivator(LogicalKeyboardKey.end): IcSliderAdjustIntent(
    IcSliderAdjustment.toMax,
  ),
};

/// Returns the effective single-step increment for a slider.
double icSliderEffectiveStep({
  required double min,
  required double max,
  required double step,
}) {
  if (step > 0) return step;
  return math.max(0.0001, max - min) / 100.0;
}

/// Snaps [raw] to the nearest [step] grid point anchored at [min] and clamps
/// the result within `[clampMin ?? min, clampMax ?? max]`.
double icSliderSnap({
  required double raw,
  required double min,
  required double max,
  required double step,
  double? clampMin,
  double? clampMax,
}) {
  final low = clampMin ?? min;
  final high = clampMax ?? max;
  final clamped = raw.clamp(low, high);
  if (step <= 0) return clamped;
  final steps = ((clamped - min) / step).round();
  final snapped = double.parse((min + steps * step).toStringAsFixed(10));
  return snapped.clamp(low, high);
}

/// Computes the next slider value for [adjustment].
double icSliderComputeValue({
  required IcSliderAdjustment adjustment,
  required double value,
  required double min,
  required double max,
  required double step,
  double? clampMin,
  double? clampMax,
}) {
  final low = clampMin ?? min;
  final high = clampMax ?? max;
  final span = math.max(0.0001, max - min);
  final smallDelta = icSliderEffectiveStep(min: min, max: max, step: step);
  final pageDelta = step > 0 ? step * 10 : span * 0.1;

  final raw = switch (adjustment) {
    IcSliderAdjustment.decrement => value - smallDelta,
    IcSliderAdjustment.increment => value + smallDelta,
    IcSliderAdjustment.pageDecrement => value - pageDelta,
    IcSliderAdjustment.pageIncrement => value + pageDelta,
    IcSliderAdjustment.toMin => low,
    IcSliderAdjustment.toMax => high,
  };

  return icSliderSnap(
    raw: raw,
    min: min,
    max: max,
    step: step,
    clampMin: low,
    clampMax: high,
  );
}

/// Builds the [FocusableActionDetector] action map for [IcSliderAdjustIntent].
Map<Type, Action<Intent>> icSliderActions({
  required bool enabled,
  required double value,
  required double min,
  required double max,
  required double step,
  required ValueChanged<double>? onChanged,
  double? clampMin,
  double? clampMax,
}) {
  return {
    IcSliderAdjustIntent: CallbackAction<IcSliderAdjustIntent>(
      onInvoke: (intent) {
        if (!enabled || onChanged == null) return null;
        final next = icSliderComputeValue(
          adjustment: intent.adjustment,
          value: value,
          min: min,
          max: max,
          step: step,
          clampMin: clampMin,
          clampMax: clampMax,
        );
        if (next != value) {
          onChanged(next);
        }
        return null;
      },
    ),
  };
}
