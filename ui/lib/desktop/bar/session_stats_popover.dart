import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/core/models/domain_models.dart';

class SessionTelemetrySnapshot {
  const SessionTelemetrySnapshot({
    required this.turns,
    required this.steps,
    required this.modelName,
    required this.totalTokens,
    required this.apiEquivalentUsd,
    required this.avgTokPerSec,
    required this.peakTokPerSec,
    required this.latestTokPerSec,
    required this.cacheHitRate,
    required this.ttftSeconds,
    required this.speedHistory,
    required this.cacheHistory,
    required this.modelTime,
    required this.toolTime,
  });

  final int turns;
  final int steps;
  final String modelName;
  final int totalTokens;
  final double apiEquivalentUsd;
  final double avgTokPerSec;
  final double peakTokPerSec;
  final double latestTokPerSec;
  final double cacheHitRate;
  final double ttftSeconds;
  final List<double> speedHistory;
  final List<double> cacheHistory;
  final Duration modelTime;
  final Duration toolTime;

  factory SessionTelemetrySnapshot.fromComputeSummary(
    ComputeSummary? summary, {
    required int tokensToday,
  }) {
    if (summary == null) {
      return SessionTelemetrySnapshot(
        turns: 0,
        steps: 0,
        modelName: 'local / auto',
        totalTokens: tokensToday,
        apiEquivalentUsd: 0.0,
        avgTokPerSec: 0.0,
        peakTokPerSec: 0.0,
        latestTokPerSec: 0.0,
        cacheHitRate: 0.0,
        ttftSeconds: 0.0,
        speedHistory: const [0, 0],
        cacheHistory: const [0, 0],
        modelTime: Duration.zero,
        toolTime: Duration.zero,
      );
    }

    final rows = summary.rows;
    final totalCalls = rows.fold<int>(0, (sum, r) => sum + r.count);
    final sortedBySpend = [...rows]
      ..sort((a, b) => b.micros.compareTo(a.micros));
    final primaryModel = sortedBySpend.isNotEmpty
        ? sortedBySpend.first.key
        : 'local / auto';
    final effectiveMicros = summary.knownListPriceMicros ?? summary.spentMicros;
    final usd = effectiveMicros / 1000000.0;
    final history = rows.length >= 2
        ? rows.map((r) => r.count.toDouble()).toList(growable: false)
        : <double>[0, totalCalls.toDouble()];

    return SessionTelemetrySnapshot(
      turns: totalCalls,
      steps: rows.length,
      modelName: primaryModel,
      totalTokens: tokensToday,
      apiEquivalentUsd: usd,
      avgTokPerSec: 0.0,
      peakTokPerSec: 0.0,
      latestTokPerSec: 0.0,
      cacheHitRate: 0.0,
      ttftSeconds: 0.0,
      speedHistory: history,
      cacheHistory: const [0, 0],
      modelTime: Duration.zero,
      toolTime: Duration.zero,
    );
  }
}

class SessionStatsPopover extends StatelessWidget {
  const SessionStatsPopover({super.key, required this.snapshot});

  final SessionTelemetrySnapshot snapshot;

  String _fmtTokens(int tokens) {
    if (tokens >= 1000000) return '${(tokens / 1000000).toStringAsFixed(1)}M';
    if (tokens >= 1000) return '${(tokens / 1000).toStringAsFixed(1)}K';
    return '$tokens';
  }

  String _fmtDuration(Duration d) {
    final m = d.inMinutes;
    final s = d.inSeconds % 60;
    return m > 0 ? '${m}m ${s}s' : '${s}s';
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return UiAcrylicSurface(
      radius: tokens.card,
      color: c.chrome,
      borderColor: c.chromeBorder,
      shadows: UiShadows.xl(c),
      padding: const EdgeInsets.all(14),
      child: SizedBox(
        width: 292,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(
              'Session statistics',
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.textMuted,
              ),
            ),
            const SizedBox(height: 10),
            _StatRow(
              'Turns / steps',
              '${snapshot.turns} / ${snapshot.steps}',
              c,
            ),
            _StatRow('Actual model', snapshot.modelName, c),
            _StatRow('Total tokens', _fmtTokens(snapshot.totalTokens), c),
            _StatRow(
              'API equivalent',
              '\$${snapshot.apiEquivalentUsd.toStringAsFixed(2)}',
              c,
            ),
            _StatRow(
              'Average speed',
              '${snapshot.avgTokPerSec.toStringAsFixed(1)} tok/s',
              c,
            ),
            _StatRow(
              'Peak request speed',
              '${snapshot.peakTokPerSec.toStringAsFixed(1)} tok/s',
              c,
            ),
            _StatRow(
              'Latest speed',
              '${snapshot.latestTokPerSec.toStringAsFixed(1)} tok/s',
              c,
            ),
            const SizedBox(height: 10),
            Container(
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(tokens.button),
                border: Border.all(color: c.borderHairline),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Row(
                    children: [
                      Text(
                        'Throughput & cache',
                        style: UiType.textStyle(11.5, color: c.textMuted),
                      ),
                      const Spacer(),
                      Text(
                        'Avg ${snapshot.avgTokPerSec.toStringAsFixed(1)} tok/s',
                        style: UiType.textStyle(
                          11.5,
                          color: c.textMuted,
                          tnum: true,
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 8),
                  SizedBox(
                    height: 64,
                    child: CustomPaint(
                      painter: _SparklinePainter(
                        speed: snapshot.speedHistory,
                        cache: snapshot.cacheHistory,
                        speedColor: c.accent,
                        cacheColor: c.done,
                        gridColor: c.borderHairline,
                      ),
                    ),
                  ),
                  const SizedBox(height: 6),
                  Row(
                    children: [
                      _LegendDot(color: c.accent, label: 'Speed (tok/s)', c: c),
                      const SizedBox(width: 12),
                      _LegendDot(color: c.done, label: 'Cache hit (%)', c: c),
                    ],
                  ),
                ],
              ),
            ),
            const SizedBox(height: 10),
            _StatRow(
              'Cache hit',
              '${(snapshot.cacheHitRate * 100).toStringAsFixed(1)}%',
              c,
            ),
            Divider(color: c.borderHairline, height: 18),
            _StatRow('Model time', _fmtDuration(snapshot.modelTime), c),
            _StatRow('Tool time', _fmtDuration(snapshot.toolTime), c),
            _StatRow(
              'First token latency',
              '${snapshot.ttftSeconds.toStringAsFixed(1)}s',
              c,
            ),
          ],
        ),
      ),
    );
  }
}

class _StatRow extends StatelessWidget {
  const _StatRow(this.label, this.value, this.c);

  final String label;
  final String value;
  final UiColors c;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 3.5),
      child: Row(
        children: [
          Text(label, style: UiType.textStyle(12.5, color: c.textMuted)),
          const Spacer(),
          Text(
            value,
            style: UiType.textStyle(
              12.5,
              weight: FontWeight.w600,
              color: c.textStrong,
              tnum: true,
            ),
          ),
        ],
      ),
    );
  }
}

class _LegendDot extends StatelessWidget {
  const _LegendDot({required this.color, required this.label, required this.c});

  final Color color;
  final String label;
  final UiColors c;

  @override
  Widget build(BuildContext context) {
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Container(width: 8, height: 2.5, color: color),
        const SizedBox(width: 4),
        Text(label, style: UiType.textStyle(11.5, color: c.textMuted)),
      ],
    );
  }
}

class _SparklinePainter extends CustomPainter {
  const _SparklinePainter({
    required this.speed,
    required this.cache,
    required this.speedColor,
    required this.cacheColor,
    required this.gridColor,
  });

  final List<double> speed;
  final List<double> cache;
  final Color speedColor;
  final Color cacheColor;
  final Color gridColor;

  @override
  void paint(Canvas canvas, Size size) {
    final gridPaint = Paint()
      ..color = gridColor
      ..strokeWidth = 1;
    canvas.drawLine(
      Offset(0, size.height * 0.5),
      Offset(size.width, size.height * 0.5),
      gridPaint,
    );

    _drawLine(canvas, size, cache, 1.0, cacheColor);
    final maxSpeed = speed.isEmpty
        ? 1.0
        : speed.reduce(math.max).clamp(1.0, double.infinity);
    _drawLine(canvas, size, speed, maxSpeed, speedColor);
  }

  void _drawLine(
    Canvas canvas,
    Size size,
    List<double> values,
    double maxVal,
    Color color,
  ) {
    if (values.length < 2) return;
    final path = Path();
    for (var i = 0; i < values.length; i++) {
      final x = (i / (values.length - 1)) * size.width;
      final y =
          size.height - ((values[i] / maxVal).clamp(0.0, 1.0) * size.height);
      if (i == 0) {
        path.moveTo(x, y);
      } else {
        path.lineTo(x, y);
      }
    }
    canvas.drawPath(
      path,
      Paint()
        ..color = color
        ..style = PaintingStyle.stroke
        ..strokeWidth = 2,
    );
  }

  @override
  bool shouldRepaint(covariant _SparklinePainter oldDelegate) =>
      oldDelegate.speed != speed || oldDelegate.cache != cache;
}
