import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Pure sovereign arc progress ring / spinner (UI Kit V8 Page 06b).
final class IcProgressRing extends StatefulWidget {
  const IcProgressRing({
    super.key,
    this.size = 24,
    this.value,
    this.color,
    this.strokeWidth,
    this.animate = true,
    this.semanticsLabel,
  });

  final double size;
  final double? value;
  final Color? color;
  final double? strokeWidth;
  final bool animate;
  final String? semanticsLabel;

  @override
  State<IcProgressRing> createState() => _IcProgressRingState();
}

final class _IcProgressRingState extends State<IcProgressRing>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 900),
  );

  void _syncAnimation(bool reduced) {
    final shouldRun = widget.value == null && widget.animate && !reduced;
    if (shouldRun && !_controller.isAnimating) {
      _controller.repeat();
    } else if (!shouldRun) {
      if (_controller.isAnimating) _controller.stop();
      if (reduced || !widget.animate) _controller.value = 0.0;
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _syncAnimation(IcTheme.of(context).motion.isReduced);
  }

  @override
  void didUpdateWidget(IcProgressRing old) {
    super.didUpdateWidget(old);
    _syncAnimation(IcTheme.of(context).motion.isReduced);
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final ringColor = widget.color ?? t.colors.accent;
    final stroke =
        widget.strokeWidth ??
        (widget.size <= 18
            ? 2.0
            : widget.size <= 26
            ? 2.5
            : 3.0);

    final clamped = (widget.value ?? 0.0).clamp(0.0, 1.0);
    final statusLabel =
        widget.semanticsLabel ??
        (widget.value != null ? '${(clamped * 100).round()}%' : 'Loading...');
    final showTrack =
        widget.value != null || t.motion.isReduced || !widget.animate;

    return Semantics(
      label: statusLabel,
      value: widget.value != null ? '${(clamped * 100).round()}%' : null,
      child: SizedBox(
        width: widget.size,
        height: widget.size,
        child: AnimatedBuilder(
          animation: _controller,
          builder: (_, _) => CustomPaint(
            painter: _RingPainter(
              color: ringColor,
              trackColor: showTrack ? t.colors.border : null,
              strokeWidth: stroke,
              startAngle: widget.value != null
                  ? -math.pi / 2
                  : _controller.value * math.pi * 2 - math.pi / 2,
              sweepAngle: widget.value != null
                  ? clamped * math.pi * 2
                  : math.pi * 1.45,
            ),
          ),
        ),
      ),
    );
  }
}

final class _RingPainter extends CustomPainter {
  const _RingPainter({
    required this.color,
    required this.trackColor,
    required this.strokeWidth,
    required this.startAngle,
    required this.sweepAngle,
  });

  final Color color;
  final Color? trackColor;
  final double strokeWidth;
  final double startAngle;
  final double sweepAngle;

  @override
  void paint(Canvas canvas, Size size) {
    final rect = (Offset.zero & size).deflate(strokeWidth / 2);
    if (trackColor != null) {
      final trackPaint = Paint()
        ..color = trackColor!
        ..style = PaintingStyle.stroke
        ..strokeWidth = strokeWidth;
      canvas.drawOval(rect, trackPaint);
    }
    final paint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = strokeWidth
      ..strokeCap = StrokeCap.round;
    canvas.drawArc(rect, startAngle, sweepAngle, false, paint);
  }

  @override
  bool shouldRepaint(covariant _RingPainter old) =>
      old.color != color ||
      old.trackColor != trackColor ||
      old.strokeWidth != strokeWidth ||
      old.startAngle != startAngle ||
      old.sweepAngle != sweepAngle;
}
