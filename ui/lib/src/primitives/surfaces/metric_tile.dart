import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../design/app_icon/ic_app_icon.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';
import '../feedback/badge.dart';

/// Live workspace KPI tile (`FigCraft` `Data/MetricTile`) with tabular metric
/// value, directional delta pill, status badge, smooth Canvas sparkline with
/// dashed threshold rule, and quick actions.
final class UiMetricTile extends StatefulWidget {
  const UiMetricTile({
    super.key,
    required this.title,
    required this.value,
    this.tileId = '',
    this.appId = 'workspace',
    this.delta,
    this.deltaTone = TagTone.neutral,
    this.statusLabel,
    this.statusTone = TagTone.neutral,
    this.sparkline,
    this.threshold,
    this.actions = const [],
    this.leading,
  });

  final String title;
  final String value;
  final String tileId;
  final String appId;
  final String? delta;
  final TagTone deltaTone;
  final String? statusLabel;
  final TagTone statusTone;
  final List<double>? sparkline;
  final double? threshold;
  final List<Widget> actions;
  final Widget? leading;

  @override
  State<UiMetricTile> createState() => _UiMetricTileState();
}

class _UiMetricTileState extends State<UiMetricTile> {
  int? _hoverIndex;

  IconData? _statusIcon(TagTone tone) => switch (tone) {
    TagTone.done => LucideIcons.circleCheck,
    TagTone.working => LucideIcons.activity,
    TagTone.error => LucideIcons.triangleAlert,
    TagTone.accent => LucideIcons.bellRing,
    TagTone.neutral => null,
  };

  IconData _deltaIcon(String delta, TagTone tone) {
    final trimmed = delta.trimLeft();
    if (trimmed.startsWith('+') || trimmed.startsWith('▲')) {
      return LucideIcons.trendingUp;
    }
    if (trimmed.startsWith('-') ||
        trimmed.startsWith('−') ||
        trimmed.startsWith('▼')) {
      return LucideIcons.trendingDown;
    }
    return switch (tone) {
      TagTone.done => LucideIcons.trendingUp,
      TagTone.error => LucideIcons.trendingDown,
      _ => LucideIcons.minus,
    };
  }

  String _formatHoverValue(double v) {
    if (v.abs() >= 1000) {
      return v.toStringAsFixed(v == v.roundToDouble() ? 0 : 2);
    }
    return v == v.roundToDouble() ? v.toInt().toString() : v.toStringAsFixed(2);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final statusLabel = widget.statusLabel;
    final statusTone = widget.statusTone;
    final delta = widget.delta;
    final deltaTone = widget.deltaTone;
    final points = widget.sparkline;
    final hasSparkline = points != null && points.isNotEmpty;
    final effectiveId = widget.tileId.isNotEmpty ? widget.tileId : widget.title;

    final lineColor = switch (statusTone) {
      TagTone.done => c.done,
      TagTone.working => c.working,
      TagTone.error => c.error,
      TagTone.accent || TagTone.neutral => c.accent,
    };

    return Container(
      key: ValueKey('metricTile:$effectiveId'),
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiTokens.of(context).card),
        border: Border.all(color: c.borderHairline),
        boxShadow: UiShadows.xs(c),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              widget.leading ??
                  IcAppIcon(
                    appId: widget.appId.isEmpty ? 'workspace' : widget.appId,
                    size: 22,
                  ),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  widget.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  ),
                ),
              ),
              if (statusLabel != null && statusLabel.isNotEmpty) ...[
                const SizedBox(width: 8),
                TagPill(
                  label: statusLabel,
                  tone: statusTone,
                  icon: _statusIcon(statusTone),
                ),
              ],
            ],
          ),
          const SizedBox(height: 12),
          Wrap(
            spacing: 8,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Text(
                widget.value,
                style: UiType.textStyle(
                  28,
                  weight: FontWeight.w700,
                  color: c.textStrong,
                  tnum: true,
                ),
              ),
              if (delta != null && delta.isNotEmpty)
                TagPill(
                  label: delta,
                  tone: deltaTone,
                  icon: _deltaIcon(delta, deltaTone),
                ),
            ],
          ),
          if (hasSparkline) ...[
            const SizedBox(height: 12),
            _buildSparklineArea(
              c,
              effectiveId,
              points,
              widget.threshold,
              lineColor,
            ),
          ] else if (widget.threshold != null) ...[
            const SizedBox(height: 8),
            Row(
              children: [
                Icon(LucideIcons.bell, size: 12, color: c.working),
                const SizedBox(width: 5),
                Text(
                  'Threshold ${_formatHoverValue(widget.threshold!)}',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w500,
                    color: c.textMuted,
                    tnum: true,
                  ),
                ),
              ],
            ),
          ],
          if (widget.actions.isNotEmpty) ...[
            const SizedBox(height: 12),
            Wrap(spacing: 8, runSpacing: 8, children: widget.actions),
          ],
        ],
      ),
    );
  }

  Widget _buildSparklineArea(
    UiColors c,
    String effectiveId,
    List<double> points,
    double? threshold,
    Color lineColor,
  ) {
    final activeIdx = _hoverIndex != null && _hoverIndex! < points.length
        ? _hoverIndex
        : null;

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        LayoutBuilder(
          builder: (context, constraints) {
            final width = constraints.maxWidth.isFinite
                ? constraints.maxWidth
                : 240.0;
            return MouseRegion(
              onHover: (e) {
                if (points.length < 2 || width <= 0) return;
                final ratio = (e.localPosition.dx / width).clamp(0.0, 1.0);
                final idx = (ratio * (points.length - 1)).round();
                if (idx != _hoverIndex) {
                  setState(() => _hoverIndex = idx);
                }
              },
              onExit: (_) {
                if (_hoverIndex != null) {
                  setState(() => _hoverIndex = null);
                }
              },
              child: SizedBox(
                height: 48,
                width: width,
                child: CustomPaint(
                  key: ValueKey('sparkline:$effectiveId'),
                  painter: SparklinePainter(
                    points: points,
                    threshold: threshold,
                    lineColor: lineColor,
                    thresholdColor: c.working,
                    baselineColor: c.borderHairline,
                    hoverIndex: activeIdx,
                    dotBorderColor: c.surfaceCard,
                  ),
                ),
              ),
            );
          },
        ),
        if (threshold != null || activeIdx != null) ...[
          const SizedBox(height: 6),
          Row(
            children: [
              if (threshold != null)
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Container(
                      width: 10,
                      height: 2,
                      color: c.working.withValues(alpha: 0.85),
                    ),
                    const SizedBox(width: 5),
                    Text(
                      'Threshold ${_formatHoverValue(threshold)}',
                      style: UiType.textStyle(
                        11.5,
                        weight: FontWeight.w500,
                        color: c.textMuted,
                        tnum: true,
                      ),
                    ),
                  ],
                ),
              const Spacer(),
              if (activeIdx != null)
                Text(
                  _formatHoverValue(points[activeIdx]),
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                    tnum: true,
                  ),
                ),
            ],
          ),
        ],
      ],
    );
  }
}

/// Custom painter for [UiMetricTile]'s smooth sparkline + area fill +
/// optional horizontal dashed threshold line.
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
