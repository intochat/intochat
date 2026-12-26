import 'package:flutter/material.dart';

import 'brain_observatory_models.dart';

class BrainObservatoryView extends StatelessWidget {
  const BrainObservatoryView({super.key, required this.scorecard});

  final GiScorecardModel scorecard;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final tt = Theme.of(context).textTheme;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: <Widget>[
          _buildHeaderCard(cs, tt),
          const SizedBox(height: 16),
          _buildMetricsGrid(cs, tt),
          const SizedBox(height: 16),
          _buildGrowthCurveCard(cs, tt),
          const SizedBox(height: 16),
          _buildKnowledgePacksCard(cs, tt),
        ],
      ),
    );
  }

  Widget _buildHeaderCard(ColorScheme cs, TextTheme tt) {
    final scoreLabel =
        '${scorecard.compositeGiIqScore.toStringAsFixed(1)} / 100';
    return Card(
      color: cs.surfaceContainerLow,
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Wrap(
          alignment: WrapAlignment.spaceBetween,
          crossAxisAlignment: WrapCrossAlignment.center,
          spacing: 12,
          runSpacing: 12,
          children: <Widget>[
            Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: <Widget>[
                Text(
                  'Brain & Memory Observatory',
                  style: tt.titleLarge?.copyWith(
                    color: cs.onSurface,
                    fontWeight: FontWeight.w600,
                  ),
                ),
                const SizedBox(height: 4),
                Wrap(
                  spacing: 8,
                  runSpacing: 4,
                  children: <Widget>[
                    Text(
                      scorecard.brainId,
                      style: tt.bodyMedium?.copyWith(
                        color: cs.onSurfaceVariant,
                      ),
                    ),
                    Text(
                      scorecard.epochId,
                      style: tt.labelMedium?.copyWith(
                        color: cs.primary,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                  ],
                ),
              ],
            ),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
              decoration: BoxDecoration(
                color: cs.primaryContainer,
                borderRadius: BorderRadius.circular(20),
              ),
              child: Text(
                scoreLabel,
                style: tt.titleMedium?.copyWith(
                  color: cs.onPrimaryContainer,
                  fontWeight: FontWeight.w700,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildMetricsGrid(ColorScheme cs, TextTheme tt) {
    final m = scorecard.metrics;
    final items = <({String label, String value})>[
      (
        label: 'System-1 <1ms · 0 tokens',
        value: '${m.system1MedianMs.toStringAsFixed(1)}ms',
      ),
      (
        label: 'M1 Task Accuracy',
        value: '${m.m1TaskAccuracy.toStringAsFixed(1)}%',
      ),
      (
        label: 'M4 System-1 Offload',
        value: '${m.m4System1Offload.toStringAsFixed(1)}%',
      ),
      (label: 'M6 Recall', value: '${m.m6Recall.toStringAsFixed(1)}%'),
      (label: 'M7 Inhibition', value: '${m.m7Inhibition.toStringAsFixed(1)}%'),
      (label: 'Knots', value: '${scorecard.knotCount}'),
      (label: 'CSR Synapses', value: '${scorecard.edgeCount}'),
      (label: 'Promoted Rules', value: '${scorecard.promotedRuleCount}'),
    ];

    return Wrap(
      spacing: 12,
      runSpacing: 12,
      children: items
          .map(
            (({String label, String value}) item) => ConstrainedBox(
              constraints: const BoxConstraints(minWidth: 156, maxWidth: 260),
              child: Card(
                color: cs.surfaceContainer,
                child: Padding(
                  padding: const EdgeInsets.all(12),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    mainAxisSize: MainAxisSize.min,
                    children: <Widget>[
                      Text(
                        item.label,
                        style: tt.labelMedium?.copyWith(
                          color: cs.onSurfaceVariant,
                        ),
                      ),
                      const SizedBox(height: 6),
                      Text(
                        item.value,
                        style: tt.titleMedium?.copyWith(
                          color: cs.onSurface,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          )
          .toList(growable: false),
    );
  }

  Widget _buildGrowthCurveCard(ColorScheme cs, TextTheme tt) {
    return Card(
      color: cs.surfaceContainerLow,
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: <Widget>[
            Text(
              '4-Epoch Self-Evolution Growth Curve',
              style: tt.titleMedium?.copyWith(
                color: cs.onSurface,
                fontWeight: FontWeight.w600,
              ),
            ),
            const SizedBox(height: 12),
            ...scorecard.history.map((GiEpochPoint point) {
              final progress = (point.score / 100.0).clamp(0.0, 1.0);
              return Padding(
                padding: const EdgeInsets.only(bottom: 10),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: <Widget>[
                    Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: <Widget>[
                        Text(
                          point.epochId,
                          style: tt.labelLarge?.copyWith(color: cs.onSurface),
                        ),
                        Text(
                          '${point.score.toStringAsFixed(1)} / 100',
                          style: tt.labelMedium?.copyWith(
                            color: cs.primary,
                            fontWeight: FontWeight.w600,
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 4),
                    LinearProgressIndicator(
                      value: progress,
                      backgroundColor: cs.surfaceContainerHighest,
                      color: cs.primary,
                    ),
                  ],
                ),
              );
            }),
          ],
        ),
      ),
    );
  }

  Widget _buildKnowledgePacksCard(ColorScheme cs, TextTheme tt) {
    return Card(
      color: cs.surfaceContainerLow,
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            Text(
              'Installed Flagship Knowledge Packs',
              style: tt.titleMedium?.copyWith(
                color: cs.onSurface,
                fontWeight: FontWeight.w600,
              ),
            ),
            const SizedBox(height: 12),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: scorecard.installedKnowledgePacks
                  .map(
                    (String packId) => Chip(
                      backgroundColor: cs.secondaryContainer,
                      label: Text(
                        packId,
                        style: tt.labelMedium?.copyWith(
                          color: cs.onSecondaryContainer,
                        ),
                      ),
                    ),
                  )
                  .toList(growable: false),
            ),
          ],
        ),
      ),
    );
  }
}
