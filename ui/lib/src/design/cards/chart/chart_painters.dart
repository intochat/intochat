part of 'chart_card.dart';

class _ChartPainter extends CustomPainter {
  _ChartPainter({
    required this.kind,
    required this.values,
    this.compare,
    required this.context,
    required this.top,
    required this.ticks,
    required this.axisWidth,
    required this.plotHeight,
    required this.accent,
    required this.accentHover,
    required this.grid,
    required this.surface,
    required this.hover,
  });

  final ChartKind kind;
  final List<double> values;
  final List<double>? compare;
  final Color context;
  final double top;
  final List<double> ticks;
  final double axisWidth;
  final double plotHeight;
  final Color accent;
  final Color accentHover;
  final Color grid;
  final Color surface;
  final int? hover;

  @override
  void paint(Canvas canvas, Size size) {
    final plotW = size.width - axisWidth;
    final slot = plotW / values.length;
    double xOf(int i) => axisWidth + slot * (i + 0.5);
    double yOf(double v) => 10 + (plotHeight - 10) * (1 - v / top);

    // Hairline grid at the ticks; the baseline is the 0 tick.
    final gridPaint = Paint()
      ..color = grid
      ..strokeWidth = 1;
    for (final t in ticks) {
      final y = yOf(t).roundToDouble() + 0.5;
      canvas.drawLine(Offset(axisWidth, y), Offset(size.width, y), gridPaint);
    }

    final cmp = compare;
    void column(double left, double w, double v, Color color) {
      final rect = Rect.fromLTRB(left, yOf(v), left + w, yOf(0));
      canvas.drawRRect(
        RRect.fromRectAndCorners(
          rect,
          topLeft: const Radius.circular(4),
          topRight: const Radius.circular(4),
        ),
        Paint()..color = color,
      );
    }

    if (kind == ChartKind.columns) {
      if (cmp != null) {
        // Pairs: last year left in grey, this year right in the accent, 2px apart.
        final w = math.min(16.0, (slot * 0.6 - 2) / 2);
        for (var i = 0; i < values.length; i++) {
          final x = xOf(i);
          column(x - w - 1, w, cmp[i], context);
          column(x + 1, w, values[i], hover == i ? accentHover : accent);
        }
        return;
      }
      // Thin columns, 24px at most, 4px rounded top, square on the baseline.
      final w = math.min(24.0, slot - 2 - slot * 0.4);
      for (var i = 0; i < values.length; i++) {
        final x = xOf(i);
        column(x - w / 2, w, values[i], hover == i ? accentHover : accent);
      }
      return;
    }

    // The comparison line first, dashed, so the accent line stays on top.
    if (cmp != null) {
      final dash = Paint()
        ..color = context
        ..style = PaintingStyle.stroke
        ..strokeWidth = 2
        ..strokeCap = StrokeCap.round;
      for (var i = 0; i + 1 < cmp.length; i++) {
        final a = Offset(xOf(i), yOf(cmp[i]));
        final b = Offset(xOf(i + 1), yOf(cmp[i + 1]));
        final len = (b - a).distance;
        for (double t = 0; t < len; t += 9) {
          canvas.drawLine(
            a + (b - a) * (t / len),
            a + (b - a) * (math.min(t + 4, len) / len),
            dash,
          );
        }
      }
    }

    // Line: 2px, round joins, a 10% wash under it, end dot with a surface ring.
    final path = Path();
    final area = Path()..moveTo(xOf(0), yOf(0));
    for (var i = 0; i < values.length; i++) {
      final p = Offset(xOf(i), yOf(values[i]));
      i == 0 ? path.moveTo(p.dx, p.dy) : path.lineTo(p.dx, p.dy);
      area.lineTo(p.dx, p.dy);
    }
    area
      ..lineTo(xOf(values.length - 1), yOf(0))
      ..close();
    if (kind == ChartKind.area) {
      final fillRect = Rect.fromLTWH(axisWidth, 0, plotW, plotHeight);
      canvas.drawPath(
        area,
        Paint()
          ..shader = LinearGradient(
            begin: Alignment.topCenter,
            end: Alignment.bottomCenter,
            colors: [
              accent.withValues(alpha: 0.22),
              accent.withValues(alpha: 0.03),
            ],
          ).createShader(fillRect),
      );
    } else if (cmp == null) {
      canvas.drawPath(area, Paint()..color = accent.withValues(alpha: 0.1));
    }
    canvas.drawPath(
      path,
      Paint()
        ..color = accent
        ..style = PaintingStyle.stroke
        ..strokeWidth = 2
        ..strokeJoin = StrokeJoin.round
        ..strokeCap = StrokeCap.round,
    );
    void dot(int i) {
      final p = Offset(xOf(i), yOf(values[i]));
      canvas.drawCircle(p, 6, Paint()..color = surface);
      canvas.drawCircle(p, 4, Paint()..color = accent);
    }

    void contextDot(int i) {
      final p = Offset(xOf(i), yOf(cmp![i]));
      canvas.drawCircle(p, 6, Paint()..color = surface);
      canvas.drawCircle(p, 4, Paint()..color = context);
    }

    if (hover != null) {
      final x = xOf(hover!).roundToDouble() + 0.5;
      canvas.drawLine(
        Offset(x, yOf(top)),
        Offset(x, yOf(0)),
        gridPaint..color = accent.withValues(alpha: 0.35),
      );
      if (cmp != null) contextDot(hover!);
      dot(hover!);
    }
    if (cmp != null) contextDot(values.length - 1);
    dot(values.length - 1);
  }

  @override
  bool shouldRepaint(_ChartPainter old) =>
      old.hover != hover ||
      old.values != values ||
      old.compare != compare ||
      old.accent != accent ||
      old.context != context ||
      old.kind != kind;
}

class _PiePainter extends CustomPainter {
  const _PiePainter({
    required this.values,
    required this.colors,
    required this.surface,
    required this.hover,
  });

  final List<double> values;
  final List<Color> colors;
  final Color surface;
  final int? hover;

  @override
  void paint(Canvas canvas, Size size) {
    final total = values.fold<double>(0, (a, b) => a + b);
    final center = Offset(size.width / 2, size.height / 2);
    final radius = math.min(size.width, size.height) / 2 - 4;
    if (total <= 0) return;

    var start = -math.pi / 2;
    final gapPaint = Paint()
      ..color = surface
      ..style = PaintingStyle.stroke
      ..strokeWidth = 2;

    for (var i = 0; i < values.length; i++) {
      final sweep = (values[i] / total) * math.pi * 2;
      final r = hover == i ? radius + 3 : radius;
      final rect = Rect.fromCircle(center: center, radius: r);
      final paint = Paint()
        ..color = colors[i % colors.length]
        ..style = PaintingStyle.fill;
      canvas.drawArc(rect, start, sweep, true, paint);
      canvas.drawArc(rect, start, sweep, true, gapPaint);
      start += sweep;
    }
    canvas.drawCircle(center, radius * 0.56, Paint()..color = surface);
  }

  @override
  bool shouldRepaint(_PiePainter old) =>
      old.values != values ||
      old.hover != hover ||
      old.surface != surface ||
      old.colors != colors;
}

/// Legend and tooltip key: a small square, or a short line (dashed for the
/// comparison) when the chart is a line.
class _Swatch extends StatelessWidget {
  const _Swatch({required this.color, this.line = false, this.dashed = false});

  final Color color;
  final bool line;
  final bool dashed;

  @override
  Widget build(BuildContext context) {
    if (!line) {
      return Container(
        width: 10,
        height: 10,
        decoration: BoxDecoration(
          color: color,
          borderRadius: BorderRadius.circular(2),
        ),
      );
    }
    return SizedBox(
      width: 16,
      height: 10,
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          for (var i = 0; i < (dashed ? 2 : 1); i++)
            Container(
              width: dashed ? 6 : 16,
              height: 2,
              decoration: BoxDecoration(
                color: color,
                borderRadius: BorderRadius.circular(1),
              ),
            ),
        ],
      ),
    );
  }
}
