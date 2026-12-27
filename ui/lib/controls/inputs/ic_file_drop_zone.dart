import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcFileDropZone extends StatelessWidget {
  const IcFileDropZone({
    super.key,
    required this.prompt,
    this.acceptHint,
    this.browseLabel = 'Browse files',
    this.onBrowse,
  });

  final String prompt;
  final String browseLabel;
  final String? acceptHint;
  final VoidCallback? onBrowse;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);

    return NakedButton(
      onPressed: onBrowse,
      builder: (_, state, _) => CustomPaint(
        painter: _DashedRRectPainter(
          color: state.isFocused ? t.colors.accent : t.colors.borderStrong,
          radius: t.radii.button,
          strokeWidth: 1.5,
        ),
        child: AnimatedContainer(
          duration: t.motion.micro,
          padding: EdgeInsets.symmetric(
            horizontal: t.space.p16,
            vertical: t.space.p12,
          ),
          decoration: BoxDecoration(
            color: state.isHovered ? t.colors.surface : t.colors.recessed,
            borderRadius: BorderRadius.circular(t.radii.button),
            boxShadow: state.isFocused ? t.focusRing : const [],
          ),
          child: Row(
            spacing: t.space.p10,
            children: [
              Expanded(
                child: Wrap(
                  spacing: t.space.p6,
                  runSpacing: t.space.p2,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Text(
                      prompt,
                      style: t.type.body.copyWith(
                        fontSize: 12,
                        color: t.colors.inkSecondary,
                      ),
                    ),
                    if (acceptHint != null && acceptHint!.isNotEmpty) ...[
                      Text(
                        '·',
                        style: t.type.caption.copyWith(
                          color: t.colors.inkMuted,
                        ),
                      ),
                      Text(
                        acceptHint!,
                        style: t.type.caption.copyWith(
                          color: t.colors.inkMuted,
                        ),
                      ),
                    ],
                  ],
                ),
              ),
              Text(
                browseLabel,
                style: t.type.bodyStrong.copyWith(
                  fontSize: 12,
                  color: t.colors.accent,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

final class _DashedRRectPainter extends CustomPainter {
  const _DashedRRectPainter({
    required this.color,
    required this.radius,
    required this.strokeWidth,
  });

  final Color color;
  final double radius;
  final double strokeWidth;

  @override
  void paint(Canvas canvas, Size size) {
    final rrect = RRect.fromRectAndRadius(
      Offset.zero & size,
      Radius.circular(radius),
    ).deflate(strokeWidth / 2);
    final path = Path()..addRRect(rrect);
    final paint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = strokeWidth;
    const dash = 4.0;
    const gap = 4.0;
    for (final metric in path.computeMetrics()) {
      var dist = 0.0;
      while (dist < metric.length) {
        final end = (dist + dash).clamp(0.0, metric.length);
        canvas.drawPath(metric.extractPath(dist, end), paint);
        dist += dash + gap;
      }
    }
  }

  @override
  bool shouldRepaint(covariant _DashedRRectPainter old) =>
      old.color != color ||
      old.radius != radius ||
      old.strokeWidth != strokeWidth;
}
