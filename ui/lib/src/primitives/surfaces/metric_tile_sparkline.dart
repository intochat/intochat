part of 'metric_tile.dart';

class SparklinePainter extends CustomPainter {
  const SparklinePainter({
    required this.points,
    required this.lineColor,
    required this.thresholdColor,
    required this.baselineColor,
    required this.dotBorderColor,
    this.threshold,
    this.hoverIndex,
  });

  final List<double> points;
  final double? threshold;
  final Color lineColor;
  final Color thresholdColor;
  final Color baselineColor;
  final Color dotBorderColor;
  final int? hoverIndex;

  @override
  void paint(Canvas canvas, Size size) {
    if (points.isEmpty || size.width <= 0 || size.height <= 0) return;

    const padY = 4.0;
    final usableHeight = math.max(1.0, size.height - padY * 2);

    var minVal = points.reduce(math.min);
    var maxVal = points.reduce(math.max);
    if (threshold != null) {
      minVal = math.min(minVal, threshold!);
      maxVal = math.max(maxVal, threshold!);
    }
    final span = (maxVal - minVal).abs() < 1e-9 ? 1.0 : (maxVal - minVal);

    double yFor(double value) {
      final normalized = (value - minVal) / span;
      return padY + usableHeight * (1.0 - normalized.clamp(0.0, 1.0));
    }

    double xFor(int index) {
      if (points.length == 1) return size.width / 2;
      return (index / (points.length - 1)) * size.width;
    }

    if (threshold != null) {
      final ty = yFor(threshold!);
      final dashPaint = Paint()
        ..color = thresholdColor.withValues(alpha: 0.78)
        ..strokeWidth = 1.25
        ..style = PaintingStyle.stroke;
      const dashWidth = 4.0;
      const dashGap = 3.0;
      var x = 0.0;
      while (x < size.width) {
        canvas.drawLine(
          Offset(x, ty),
          Offset(math.min(x + dashWidth, size.width), ty),
          dashPaint,
        );
        x += dashWidth + dashGap;
      }
    }

    if (points.length == 1) {
      final center = Offset(xFor(0), yFor(points.first));
      canvas.drawCircle(center, 3.5, Paint()..color = lineColor);
      return;
    }

    final coords = [
      for (var i = 0; i < points.length; i++) Offset(xFor(i), yFor(points[i])),
    ];

    final linePath = Path()..moveTo(coords.first.dx, coords.first.dy);
    for (var i = 0; i < coords.length - 1; i++) {
      final p0 = coords[i];
      final p1 = coords[i + 1];
      final midX = (p0.dx + p1.dx) / 2;
      linePath.cubicTo(midX, p0.dy, midX, p1.dy, p1.dx, p1.dy);
    }

    final fillPath = Path.from(linePath)
      ..lineTo(coords.last.dx, size.height)
      ..lineTo(coords.first.dx, size.height)
      ..close();

    final fillPaint = Paint()
      ..shader = LinearGradient(
        begin: Alignment.topCenter,
        end: Alignment.bottomCenter,
        colors: [
          lineColor.withValues(alpha: 0.24),
          lineColor.withValues(alpha: 0.0),
        ],
      ).createShader(Offset.zero & size);
    canvas.drawPath(fillPath, fillPaint);

    final strokePaint = Paint()
      ..color = lineColor
      ..strokeWidth = 2.0
      ..style = PaintingStyle.stroke
      ..strokeCap = StrokeCap.round
      ..strokeJoin = StrokeJoin.round;
    canvas.drawPath(linePath, strokePaint);

    final active =
        hoverIndex != null && hoverIndex! >= 0 && hoverIndex! < coords.length
        ? coords[hoverIndex!]
        : coords.last;

    if (hoverIndex != null) {
      final guidePaint = Paint()
        ..color = baselineColor
        ..strokeWidth = 1.0;
      canvas.drawLine(
        Offset(active.dx, 0),
        Offset(active.dx, size.height),
        guidePaint,
      );
    }

    canvas.drawCircle(active, 4.0, Paint()..color = dotBorderColor);
    canvas.drawCircle(active, 2.8, Paint()..color = lineColor);
  }

  @override
  bool shouldRepaint(covariant SparklinePainter oldDelegate) =>
      oldDelegate.points != points ||
      oldDelegate.threshold != threshold ||
      oldDelegate.lineColor != lineColor ||
      oldDelegate.thresholdColor != thresholdColor ||
      oldDelegate.hoverIndex != hoverIndex;
}
