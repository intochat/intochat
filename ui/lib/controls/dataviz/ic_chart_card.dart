import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcChartCard extends StatelessWidget {
  const IcChartCard({
    super.key,
    required this.title,
    required this.chartKind,
    required this.series,
    this.action,
  });

  final String title;
  final String chartKind;
  final List<ChartSeriesUiModel> series;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final maxVal = series.fold<double>(
      1.0,
      (acc, s) => math.max(acc, math.max(s.value.abs(), s.target?.abs() ?? 0)),
    );
    return Container(
      padding: EdgeInsets.all(t.space.p14),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p10,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(child: Text(title, style: t.type.h3)),
              IcBadge(label: chartKind.toUpperCase()),
              ?action,
            ],
          ),
          for (final item in series)
            Row(
              spacing: t.space.p8,
              children: [
                SizedBox(
                  width: 72,
                  child: Text(
                    item.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption,
                  ),
                ),
                Expanded(
                  child: LayoutBuilder(
                    builder: (_, box) {
                      final frac = (item.value.abs() / maxVal).clamp(0.0, 1.0);
                      return Container(
                        height: 10,
                        decoration: BoxDecoration(
                          color: t.colors.recessed,
                          borderRadius: BorderRadius.circular(t.radii.bar),
                        ),
                        alignment: Alignment.centerLeft,
                        child: Container(
                          width: box.maxWidth * frac,
                          decoration: BoxDecoration(
                            color: t.colors.accent,
                            borderRadius: BorderRadius.circular(t.radii.bar),
                          ),
                        ),
                      );
                    },
                  ),
                ),
                SizedBox(
                  width: 48,
                  child: Text(
                    item.value.toStringAsFixed(1),
                    textAlign: TextAlign.right,
                    style: t.type.codeSmall,
                  ),
                ),
              ],
            ),
        ],
      ),
    );
  }
}
