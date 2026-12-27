import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'ic_theme.dart';

enum IcGlyphKind {
  brainMark,
  neuronPulse,
  inoCompanion,
  splitStage,
  vaultShield,
}

final class IcGlyph extends StatelessWidget {
  const IcGlyph({
    super.key,
    required this.kind,
    this.size = 24,
    this.color,
    this.accent,
  });

  final IcGlyphKind kind;
  final double size;
  final Color? color;
  final Color? accent;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return SizedBox(
      width: size,
      height: size,
      child: CustomPaint(
        painter: _IcGlyphPainter(
          kind: kind,
          color: color ?? t.colors.ink,
          accent: accent ?? t.colors.accent,
          canvasColor: t.colors.surface,
        ),
      ),
    );
  }
}

final class _IcGlyphPainter extends CustomPainter {
  const _IcGlyphPainter({
    required this.kind,
    required this.color,
    required this.accent,
    required this.canvasColor,
  });

  final IcGlyphKind kind;
  final Color color;
  final Color accent;
  final Color canvasColor;

  @override
  void paint(Canvas canvas, Size size) {
    final stroke = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = math.max(1.5, size.width * 0.07)
      ..strokeCap = StrokeCap.round
      ..strokeJoin = StrokeJoin.round;

    final accentFill = Paint()..color = accent;
    final center = Offset(size.width / 2, size.height / 2);
    final r = size.shortestSide * 0.42;

    switch (kind) {
      case IcGlyphKind.inoCompanion:
        final halo = Paint()
          ..color = accent.withValues(alpha: 0.14)
          ..style = PaintingStyle.fill;
        canvas.drawCircle(center, r * 1.1, halo);
        canvas.drawCircle(center, r * 0.84, Paint()..color = accent);
        final eyeOffset = r * 0.26;
        final eyePaint = Paint()..color = canvasColor;
        canvas.drawCircle(
          Offset(center.dx - eyeOffset, center.dy - r * 0.08),
          r * 0.12,
          eyePaint,
        );
        canvas.drawCircle(
          Offset(center.dx + eyeOffset, center.dy - r * 0.08),
          r * 0.12,
          eyePaint,
        );
        final smile = Path()
          ..moveTo(center.dx - eyeOffset * 0.8, center.dy + r * 0.18)
          ..quadraticBezierTo(
            center.dx,
            center.dy + r * 0.36,
            center.dx + eyeOffset * 0.8,
            center.dy + r * 0.18,
          );
        canvas.drawPath(
          smile,
          Paint()
            ..color = canvasColor
            ..style = PaintingStyle.stroke
            ..strokeWidth = math.max(1.5, size.width * 0.065)
            ..strokeCap = StrokeCap.round,
        );
      case IcGlyphKind.brainMark:
        final rect = RRect.fromRectAndRadius(
          Rect.fromCenter(center: center, width: r * 1.85, height: r * 1.85),
          Radius.circular(r * 0.48),
        );
        canvas.drawRRect(rect, stroke);
        final nodes = [
          Offset(center.dx - r * 0.42, center.dy - r * 0.3),
          Offset(center.dx + r * 0.42, center.dy - r * 0.3),
          Offset(center.dx, center.dy + r * 0.38),
        ];
        canvas.drawLine(nodes[0], nodes[1], stroke..color = accent);
        canvas.drawLine(nodes[0], nodes[2], stroke);
        canvas.drawLine(nodes[1], nodes[2], stroke);
        for (final p in nodes) {
          canvas.drawCircle(p, r * 0.16, accentFill);
        }
      case IcGlyphKind.neuronPulse:
        final path = Path()
          ..moveTo(size.width * 0.1, center.dy)
          ..lineTo(size.width * 0.32, center.dy)
          ..lineTo(size.width * 0.44, size.height * 0.24)
          ..lineTo(size.width * 0.58, size.height * 0.76)
          ..lineTo(size.width * 0.7, center.dy)
          ..lineTo(size.width * 0.9, center.dy);
        canvas.drawPath(path, stroke..color = accent);
      case IcGlyphKind.splitStage:
        final outer = RRect.fromRectAndRadius(
          Rect.fromLTWH(
            size.width * 0.12,
            size.height * 0.16,
            size.width * 0.76,
            size.height * 0.68,
          ),
          Radius.circular(size.width * 0.12),
        );
        canvas.drawRRect(outer, stroke);
        canvas.drawLine(
          Offset(size.width * 0.42, size.height * 0.16),
          Offset(size.width * 0.42, size.height * 0.84),
          stroke,
        );
      case IcGlyphKind.vaultShield:
        final shield = Path()
          ..moveTo(center.dx, size.height * 0.12)
          ..lineTo(size.width * 0.84, size.height * 0.26)
          ..lineTo(size.width * 0.84, size.height * 0.54)
          ..quadraticBezierTo(
            size.width * 0.84,
            size.height * 0.78,
            center.dx,
            size.height * 0.88,
          )
          ..quadraticBezierTo(
            size.width * 0.16,
            size.height * 0.78,
            size.width * 0.16,
            size.height * 0.54,
          )
          ..lineTo(size.width * 0.16, size.height * 0.26)
          ..close();
        canvas.drawPath(shield, stroke);
        canvas.drawCircle(center, r * 0.18, accentFill);
    }
  }

  @override
  bool shouldRepaint(_IcGlyphPainter old) =>
      old.kind != kind || old.color != color || old.accent != accent;
}
