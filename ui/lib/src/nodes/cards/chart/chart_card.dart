import 'dart:math' as math;

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_shadows.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

import '../card_shell.dart';
import 'chart_models.dart';

export 'chart_models.dart';

part 'chart_painters.dart';
part 'chart_card_table.dart';
part 'chart_card_plots.dart';
part 'chart_card_pie.dart';

class ChartCard extends StatefulWidget {
  const ChartCard({
    super.key,
    required this.source,
    required this.data,
    required this.state,
    this.kind = ChartKind.columns,
    this.onOpen,
    this.onRetry,
    this.onSwitchChartKind,
    this.onCopyNeuronUri,
    this.onSelectPoint,
  });

  final CardSource source;
  final ChartData data;
  final ChartState state;
  final ChartKind kind;
  final VoidCallback? onOpen;
  final VoidCallback? onRetry;
  final ValueChanged<ChartKind>? onSwitchChartKind;
  final ValueChanged<String>? onCopyNeuronUri;
  final ValueChanged<int>? onSelectPoint;

  @override
  State<ChartCard> createState() => _ChartCardState();
}

class _ChartCardState extends State<ChartCard> {
  bool _table = false;
  int? _hover;
  late ChartKind _kind = widget.kind;

  static const _plotHeight = 180.0;
  static const _axisWidth = 56.0;

  @override
  void didUpdateWidget(covariant ChartCard oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.kind != widget.kind) {
      _kind = widget.kind;
    }
  }

  void _toggleKind() {
    final next = _kind == ChartKind.columns
        ? ChartKind.line
        : ChartKind.columns;
    setState(() => _kind = next);
    widget.onSwitchChartKind?.call(next);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final d = widget.data;
    final Widget body = switch (widget.state) {
      ChartState.loading => SizedBox(
        height: _plotHeight + 22,
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.end,
          children: [
            for (final h in const [0.35, 0.55, 0.45, 0.7, 0.5, 0.8])
              Expanded(
                child: Container(
                  height: _plotHeight * h,
                  margin: const EdgeInsets.symmetric(horizontal: 10),
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: const BorderRadius.vertical(
                      top: Radius.circular(4),
                    ),
                  ),
                ),
              ),
          ],
        ),
      ),
      ChartState.empty => Padding(
        padding: const EdgeInsets.symmetric(vertical: 24),
        child: Row(
          children: [
            Icon(LucideIcons.chartNoAxesColumn, size: 16, color: c.textMuted),
            const SizedBox(width: 10),
            Expanded(
              child: Text(
                d.emptyText,
                style: UiType.textStyle(14, color: c.textBody),
              ),
            ),
          ],
        ),
      ),
      ChartState.error => Padding(
        padding: const EdgeInsets.symmetric(vertical: 14),
        child: Row(
          children: [
            Icon(LucideIcons.triangleAlert, size: 16, color: c.error),
            const SizedBox(width: 10),
            Expanded(
              child: Text(
                d.errorText,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w500,
                  color: c.textStrong,
                ),
              ),
            ),
            UiMixButton.preset(
              label: 'Try again',
              style: UiMixButtonStyle.secondary,
              compact: true,
              onPressed: widget.onRetry,
            ),
          ],
        ),
      ),
      ChartState.ready =>
        _table
            ? _tableView(c, d)
            : Stop(
                onActivate: () {
                  final idx = _hover ?? (d.points.length - 1);
                  setState(() => _hover = idx);
                  widget.onSelectPoint?.call(idx);
                },
                onArrow: (by) => setState(
                  () => _hover =
                      ((_hover ?? (by > 0 ? -1 : d.points.length)) + by).clamp(
                        0,
                        d.points.length - 1,
                      ),
                ),
                builder: (context, v) => SelectionRing(
                  on: v.selected,
                  radius: UiTokens.of(context).xs,
                  child: _plot(c, d),
                ),
              ),
    };

    return CardShell(
      source: widget.source,
      status: widget.state == ChartState.loading
          ? CardChip(
              label: 'Looking up',
              fg: c.working,
              bg: c.workingBg,
              icon: const WorkingSpinner(size: 12),
            )
          : null,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            d.title,
            maxLines: 2,
            overflow: TextOverflow.ellipsis,
            style: UiType.textStyle(
              15,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
          const SizedBox(height: 2),
          Text(d.from, style: UiType.textStyle(12.5, color: c.textMuted)),
          if (d.compares && widget.state == ChartState.ready) ...[
            const SizedBox(height: 10),
            Row(
              children: [
                _Swatch(
                  color: c.accent,
                  line: _kind == ChartKind.line || _kind == ChartKind.area,
                ),
                const SizedBox(width: 6),
                Text(
                  d.seriesName,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                    tnum: true,
                  ),
                ),
                const SizedBox(width: 16),
                _Swatch(
                  color: c.chartContext,
                  line: _kind == ChartKind.line || _kind == ChartKind.area,
                  dashed: true,
                ),
                const SizedBox(width: 6),
                Text(
                  d.compareName,
                  style: UiType.textStyle(12.5, color: c.textBody, tnum: true),
                ),
              ],
            ),
          ],
          const SizedBox(height: 14),
          body,
          if (widget.state == ChartState.ready) ...[
            const SizedBox(height: 12),
            Wrap(
              spacing: 8,
              runSpacing: 6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Stop(
                  onActivate: () => setState(() => _table = !_table),
                  builder: (context, v) => SelectionRing(
                    on: v.selected,
                    radius: UiTokens.of(context).xs,
                    child: MouseRegion(
                      cursor: SystemMouseCursors.click,
                      child: GestureDetector(
                        onTap: () => setState(() => _table = !_table),
                        child: Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 4,
                            vertical: 2,
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Icon(
                                _table
                                    ? LucideIcons.chartColumn
                                    : LucideIcons.table,
                                size: 14,
                                color: c.accent,
                              ),
                              const SizedBox(width: 6),
                              Text(
                                _table ? 'Show as chart' : 'Show as table',
                                style: UiType.textStyle(
                                  13,
                                  weight: FontWeight.w600,
                                  color: c.accent,
                                ),
                              ),
                            ],
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
                if (!_table && widget.onSwitchChartKind != null)
                  UiMixButton.preset(
                    label: _kind == ChartKind.columns ? 'Line' : 'Columns',
                    style: UiMixButtonStyle.secondary,
                    iconData: _kind == ChartKind.columns
                        ? LucideIcons.chartLine
                        : LucideIcons.chartColumn,
                    compact: true,
                    onPressed: _toggleKind,
                  ),
                if (d.sourceNeuronUri != null)
                  UiMixButton.preset(
                    label: 'Copy URI',
                    style: UiMixButtonStyle.secondary,
                    iconData: LucideIcons.copy,
                    compact: true,
                    onPressed: () {
                      final uri = d.sourceNeuronUri!;
                      Clipboard.setData(ClipboardData(text: uri));
                      widget.onCopyNeuronUri?.call(uri);
                    },
                  ),
                if (widget.onOpen != null)
                  UiMixButton.preset(
                    label: 'Open in Sheets',
                    style: UiMixButtonStyle.secondary,
                    iconData: LucideIcons.grid3x3,
                    compact: true,
                    onPressed: widget.onOpen,
                  ),
              ],
            ),
          ],
        ],
      ),
    );
  }

  void _rebuild(VoidCallback fn) => setState(fn);
}
