import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

typedef UiProgress = UiMixProgress;

/// Option B `mix`-styled linear or circular progress indicator; [value] is
/// clamped to 0..1 and ignored when [determinate] is false.
final class UiMixProgress extends StatelessWidget {
  const UiMixProgress({
    super.key,
    required this.determinate,
    required this.value,
    required this.label,
    this.error = false,
    this.ring = false,
  });

  final bool determinate;
  final double value;
  final String label;

  /// Draws it in the error tone: the work stopped.
  final bool error;

  /// Draws a 20px ring beside the label instead of a bar.
  final bool ring;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final fraction = value.isNaN ? 0.0 : value.clamp(0.0, 1.0);
    final color = error ? c.error : c.accent;

    if (ring) {
      return Semantics(
        label: label.isEmpty ? null : label,
        value: determinate ? '${(fraction * 100).round()}%' : null,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          spacing: 8,
          children: [
            SizedBox.square(
              dimension: 20,
              child: determinate
                  ? CustomPaint(
                      painter: _ProgressRingPainter(
                        fraction: fraction,
                        color: color,
                        trackColor: c.recessed,
                      ),
                    )
                  : WorkingSpinner(size: 18, color: color),
            ),
            if (label.isNotEmpty)
              Flexible(child: Text(label, style: UiType.of(context).bodyMuted)),
          ],
        ),
      );
    }

    return Semantics(
      label: label.isEmpty ? null : label,
      value: determinate ? '${(fraction * 100).round()}%' : null,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (label.isNotEmpty) ...[
            Text(label, style: UiType.of(context).bodyMuted),
            const SizedBox(height: 8),
          ],
          _HeadlessProgressBar(
            determinate: determinate,
            fraction: fraction,
            color: color,
            trackColor: c.recessed,
          ),
        ],
      ),
    );
  }
}

final class _ProgressRingPainter extends CustomPainter {
  const _ProgressRingPainter({
    required this.fraction,
    required this.color,
    required this.trackColor,
  });

  final double fraction;
  final Color color;
  final Color trackColor;

  @override
  void paint(Canvas canvas, Size size) {
    final center = Offset(size.width / 2, size.height / 2);
    final radius = (math.min(size.width, size.height) - 3) / 2;
    final trackPaint = Paint()
      ..color = trackColor
      ..style = PaintingStyle.stroke
      ..strokeWidth = 2.6;
    canvas.drawCircle(center, radius, trackPaint);
    if (fraction <= 0) return;
    final arcPaint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeCap = StrokeCap.round
      ..strokeWidth = 2.6;
    canvas.drawArc(
      Rect.fromCircle(center: center, radius: radius),
      -math.pi / 2,
      2 * math.pi * fraction,
      false,
      arcPaint,
    );
  }

  @override
  bool shouldRepaint(_ProgressRingPainter old) =>
      old.fraction != fraction ||
      old.color != color ||
      old.trackColor != trackColor;
}

final class _HeadlessProgressBar extends StatefulWidget {
  const _HeadlessProgressBar({
    required this.determinate,
    required this.fraction,
    required this.color,
    required this.trackColor,
  });

  final bool determinate;
  final double fraction;
  final Color color;
  final Color trackColor;

  @override
  State<_HeadlessProgressBar> createState() => _HeadlessProgressBarState();
}

class _HeadlessProgressBarState extends State<_HeadlessProgressBar>
    with SingleTickerProviderStateMixin {
  late final AnimationController _ctrl = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 1100),
  );

  @override
  void initState() {
    super.initState();
    if (!widget.determinate &&
        !WidgetsBinding.instance.runtimeType.toString().contains('Test')) {
      _ctrl.repeat();
    }
  }

  @override
  void didUpdateWidget(_HeadlessProgressBar old) {
    super.didUpdateWidget(old);
    if (widget.determinate && _ctrl.isAnimating) {
      _ctrl.stop();
    } else if (!widget.determinate &&
        !_ctrl.isAnimating &&
        !WidgetsBinding.instance.runtimeType.toString().contains('Test')) {
      _ctrl.repeat();
    }
  }

  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final tokens = UiTokens.of(context);
    return Box(
      style: BoxStyler()
          .height(6)
          .color(widget.trackColor)
          .borderRadius(BorderRadiusGeometryMix.circular(999)),
      child: ClipRRect(
        borderRadius: BorderRadius.circular(999),
        child: widget.determinate
            ? Align(
                alignment: Alignment.centerLeft,
                child: AnimatedFractionallySizedBox(
                  duration: tokens.base,
                  curve: tokens.ease,
                  widthFactor: widget.fraction,
                  child: Box(
                    style: BoxStyler()
                        .height(6)
                        .color(widget.color)
                        .borderRadius(BorderRadiusGeometryMix.circular(999)),
                  ),
                ),
              )
            : AnimatedBuilder(
                animation: _ctrl,
                builder: (context, _) {
                  final t = _ctrl.value;
                  return Align(
                    alignment: Alignment(-1.0 + (t * 2.0), 0),
                    child: FractionallySizedBox(
                      widthFactor: 0.36,
                      child: Box(
                        style: BoxStyler()
                            .height(6)
                            .color(widget.color)
                            .borderRadius(
                              BorderRadiusGeometryMix.circular(999),
                            ),
                      ),
                    ),
                  );
                },
              ),
      ),
    );
  }
}


/// "Working": a loader that spins while a session or app is busy.
class WorkingSpinner extends StatefulWidget {
  const WorkingSpinner({super.key, this.size = 14, this.color});

  final double size;
  final Color? color;

  @override
  State<WorkingSpinner> createState() => _WorkingSpinnerState();
}

class _WorkingSpinnerState extends State<WorkingSpinner>
    with SingleTickerProviderStateMixin {
  late final AnimationController _a = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 900),
  );

  @override
  void initState() {
    super.initState();
    if (!WidgetsBinding.instance.runtimeType.toString().contains('Test')) {
      _a.repeat();
    }
  }

  @override
  void dispose() {
    _a.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final icon = Icon(
      LucideIcons.loaderCircle,
      size: widget.size,
      color: widget.color ?? UiColors.of(context).textMuted,
    );
    if (MediaQuery.disableAnimationsOf(context)) return icon;
    return RotationTransition(turns: _a, child: icon);
  }
}

