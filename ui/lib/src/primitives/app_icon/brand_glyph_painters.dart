import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/src/theme/icons/scene_palette.dart';

import 'ic_app_icon.dart' show IcBrandGlyph;

class IcBrandGlyphPainter extends CustomPainter {
  const IcBrandGlyphPainter({
    required this.glyph,
    required this.color,
    required this.accent,
  });

  final IcBrandGlyph glyph;
  final Color color;
  final Color accent;

  @override
  void paint(Canvas canvas, Size size) {
    final w = size.width;
    final h = size.height;
    final cx = w / 2;
    final cy = h / 2;
    final stroke = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = math.max(1.5, w * 0.095)
      ..strokeCap = StrokeCap.round
      ..strokeJoin = StrokeJoin.round;
    final fill = Paint()
      ..color = color
      ..style = PaintingStyle.fill;
    final softFill = Paint()
      ..color = color.withValues(alpha: 0.30)
      ..style = PaintingStyle.fill;
    final badgeAccent = Paint()
      ..color = AppTilePalette.inoStarGold
      ..style = PaintingStyle.fill;

    switch (glyph) {
      case IcBrandGlyph.inoStar:
        const InoStarPainter(color: AppTilePalette.glyphWhite)
            .paint(canvas, size);
        return;

      case IcBrandGlyph.aspireLogo:
        final p1 = Path()
          ..moveTo(cx, h * 0.08)
          ..lineTo(w * 0.92, h * 0.86)
          ..lineTo(w * 0.08, h * 0.86)
          ..close();
        canvas.drawPath(p1, Paint()..color = AppTilePalette.aspireDeep);
        final p2 = Path()
          ..moveTo(cx, h * 0.32)
          ..lineTo(w * 0.76, h * 0.86)
          ..lineTo(w * 0.24, h * 0.86)
          ..close();
        canvas.drawPath(p2, Paint()..color = AppTilePalette.aspireMid);
        final p3 = Path()
          ..moveTo(cx * 0.72, h * 0.56)
          ..lineTo(cx * 1.15, h * 0.86)
          ..lineTo(w * 0.14, h * 0.86)
          ..close();
        canvas.drawPath(p3, Paint()..color = AppTilePalette.aspireLight);
        return;

      case IcBrandGlyph.brainGraph:
        final nodes = <Offset>[
          Offset(cx, cy),
          Offset(w * 0.20, h * 0.24),
          Offset(w * 0.82, h * 0.26),
          Offset(w * 0.22, h * 0.78),
          Offset(w * 0.80, h * 0.76),
          Offset(cx, h * 0.12),
        ];
        final linkPaint = Paint()
          ..color = color.withValues(alpha: 0.55)
          ..strokeWidth = math.max(1.2, w * 0.065);
        for (var i = 1; i < nodes.length; i++) {
          canvas.drawLine(nodes[0], nodes[i], linkPaint);
        }
        canvas.drawLine(nodes[1], nodes[5], linkPaint);
        canvas.drawLine(nodes[2], nodes[5], linkPaint);
        canvas.drawLine(nodes[1], nodes[3], linkPaint);
        canvas.drawLine(nodes[2], nodes[4], linkPaint);
        canvas.drawCircle(nodes[0], w * 0.17, fill);
        for (var i = 1; i < nodes.length; i++) {
          canvas.drawCircle(nodes[i], w * 0.095, i == 5 ? badgeAccent : fill);
        }
        return;

      case IcBrandGlyph.workspaceCanvas:
        final r1 = RRect.fromRectAndRadius(
          Rect.fromLTWH(w * 0.08, h * 0.14, w * 0.52, h * 0.42),
          Radius.circular(w * 0.10),
        );
        final r2 = RRect.fromRectAndRadius(
          Rect.fromLTWH(w * 0.40, h * 0.44, w * 0.52, h * 0.42),
          Radius.circular(w * 0.10),
        );
        canvas.drawRRect(r1, softFill);
        canvas.drawRRect(r1, stroke);
        canvas.drawRRect(r2, fill);
        canvas.drawCircle(Offset(w * 0.78, h * 0.22), w * 0.08, badgeAccent);
        return;

      case IcBrandGlyph.filesVault:
        final folder = Path()
          ..moveTo(w * 0.10, h * 0.24)
          ..lineTo(w * 0.42, h * 0.24)
          ..lineTo(w * 0.52, h * 0.36)
          ..lineTo(w * 0.90, h * 0.36)
          ..lineTo(w * 0.90, h * 0.82)
          ..lineTo(w * 0.10, h * 0.82)
          ..close();
        canvas.drawPath(folder, softFill);
        canvas.drawPath(folder, stroke);
        canvas.drawLine(
          Offset(w * 0.26, h * 0.58),
          Offset(w * 0.74, h * 0.58),
          stroke,
        );
        return;

      case IcBrandGlyph.dataStudio:
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.14, h * 0.54, w * 0.16, h * 0.34),
            Radius.circular(w * 0.04),
          ),
          softFill,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.42, h * 0.38, w * 0.16, h * 0.50),
            Radius.circular(w * 0.04),
          ),
          softFill,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.70, h * 0.22, w * 0.16, h * 0.66),
            Radius.circular(w * 0.04),
          ),
          fill,
        );
        final curve = Path()
          ..moveTo(w * 0.14, h * 0.42)
          ..quadraticBezierTo(w * 0.45, h * 0.12, w * 0.84, h * 0.16);
        canvas.drawPath(curve, stroke);
        return;

      case IcBrandGlyph.markdrawCanvas:
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.10, h * 0.14, w * 0.36, h * 0.28),
            Radius.circular(w * 0.06),
          ),
          stroke,
        );
        canvas.drawCircle(Offset(w * 0.74, h * 0.72), w * 0.18, fill);
        canvas.drawLine(
          Offset(w * 0.46, h * 0.28),
          Offset(w * 0.60, h * 0.58),
          stroke,
        );
        return;

      case IcBrandGlyph.creatorLoop:
        canvas.drawArc(
          Rect.fromCircle(center: Offset(cx, cy), radius: w * 0.36),
          -math.pi * 0.8,
          math.pi * 1.45,
          false,
          stroke,
        );
        canvas.drawCircle(Offset(cx, cy), w * 0.14, fill);
        canvas.drawCircle(Offset(w * 0.80, h * 0.22), w * 0.10, badgeAccent);
        return;

      case IcBrandGlyph.uiGallery:
        final g = w * 0.34;
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.12, h * 0.12, g, g),
            Radius.circular(w * 0.08),
          ),
          fill,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.54, h * 0.12, g, g),
            Radius.circular(w * 0.08),
          ),
          badgeAccent,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.12, h * 0.54, g, g),
            Radius.circular(w * 0.08),
          ),
          softFill,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.54, h * 0.54, g, g),
            Radius.circular(w * 0.08),
          ),
          stroke,
        );
        return;

      case IcBrandGlyph.tasksBoard:
        final check = Path()
          ..moveTo(w * 0.18, h * 0.52)
          ..lineTo(w * 0.40, h * 0.74)
          ..lineTo(w * 0.84, h * 0.26);
        canvas.drawPath(check, stroke..strokeWidth = math.max(2.0, w * 0.12));
        return;

      case IcBrandGlyph.traceTelemetry:
        final pulse = Path()
          ..moveTo(w * 0.08, cy)
          ..lineTo(w * 0.30, cy)
          ..lineTo(w * 0.44, h * 0.18)
          ..lineTo(w * 0.60, h * 0.82)
          ..lineTo(w * 0.72, cy)
          ..lineTo(w * 0.92, cy);
        canvas.drawPath(pulse, stroke);
        return;

      case IcBrandGlyph.postReach:
        final plane = Path()
          ..moveTo(w * 0.12, h * 0.46)
          ..lineTo(w * 0.88, h * 0.16)
          ..lineTo(w * 0.62, h * 0.86)
          ..lineTo(w * 0.44, h * 0.58)
          ..close();
        canvas.drawPath(plane, softFill);
        canvas.drawPath(plane, stroke);
        return;

      case IcBrandGlyph.circlesSocial:
        canvas.drawCircle(Offset(w * 0.38, cy), w * 0.26, stroke);
        canvas.drawCircle(Offset(w * 0.64, cy), w * 0.26, softFill);
        canvas.drawCircle(Offset(w * 0.64, cy), w * 0.26, stroke);
        return;

      case IcBrandGlyph.settingsGear:
        canvas.drawCircle(Offset(cx, cy), w * 0.22, stroke);
        for (var i = 0; i < 6; i++) {
          final a = i * math.pi / 3;
          canvas.drawLine(
            Offset(cx + math.cos(a) * w * 0.26, cy + math.sin(a) * h * 0.26),
            Offset(cx + math.cos(a) * w * 0.40, cy + math.sin(a) * h * 0.40),
            stroke,
          );
        }
        return;

      case IcBrandGlyph.solidcraftCube:
        final top = Path()
          ..moveTo(cx, h * 0.12)
          ..lineTo(w * 0.86, h * 0.32)
          ..lineTo(cx, h * 0.52)
          ..lineTo(w * 0.14, h * 0.32)
          ..close();
        canvas.drawPath(top, fill);
        canvas.drawPath(top, stroke);
        final left = Path()
          ..moveTo(w * 0.14, h * 0.32)
          ..lineTo(cx, h * 0.52)
          ..lineTo(cx, h * 0.88)
          ..lineTo(w * 0.14, h * 0.68)
          ..close();
        canvas.drawPath(left, softFill);
        canvas.drawPath(left, stroke);
        final right = Path()
          ..moveTo(w * 0.86, h * 0.32)
          ..lineTo(cx, h * 0.52)
          ..lineTo(cx, h * 0.88)
          ..lineTo(w * 0.86, h * 0.68)
          ..close();
        canvas.drawPath(right, stroke);
        return;
    }
  }

  @override
  bool shouldRepaint(covariant IcBrandGlyphPainter old) =>
      old.glyph != glyph || old.color != color || old.accent != accent;
}

class InoStarPainter extends CustomPainter {
  const InoStarPainter({required this.color});
  final Color color;

  @override
  void paint(Canvas canvas, Size size) {
    final cx = size.width / 2;
    final cy = size.height / 2;
    final r = size.width / 2;
    final inner = r * 0.26;
    final path = Path();
    for (int i = 0; i < 8; i++) {
      final a = i * math.pi / 4 - math.pi / 2;
      final rad = i.isEven ? r : inner;
      final x = cx + math.cos(a) * rad;
      final y = cy + math.sin(a) * rad;
      if (i == 0) {
        path.moveTo(x, y);
      } else {
        path.lineTo(x, y);
      }
    }
    path.close();
    canvas.drawPath(path, Paint()..color = color);
    canvas.drawCircle(
      Offset(cx + r * 0.58, cy - r * 0.58),
      r * 0.13,
      Paint()..color = color.withValues(alpha: 0.85),
    );
  }

  @override
  bool shouldRepaint(covariant InoStarPainter old) => old.color != color;
}
