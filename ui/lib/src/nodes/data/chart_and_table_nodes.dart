import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../design/cards/chart/chart_card.dart';
import '../../design/cards/table_card.dart';
import '../../wire/wire.dart';
import '../core/node_common.dart';
import '../core/wire_widget_mappers.dart';
import '../node_context.dart';


Widget renderChart(ChartNode node, NodeContext ctx) {
  final select = node.select;
  return ChartCard(
    source: cardSource(node.from),
    kind: parseChartKind(node.chartKind),
    data: ChartData(
      title: node.title,
      points: [
        for (final point in node.points) ChartPoint(point.label, point.value),
      ],
      from: node.from,
      prefix: node.prefix,
      compare: node.comparePoints,
      seriesName: node.seriesName,
      compareName: node.compareName,
      sourceNeuronUri: node.sourceNeuronUri,
    ),
    state: node.points.isEmpty ? ChartState.empty : ChartState.ready,
    onSelectPoint: ctx.interactive && select != null
        ? (index) {
            if (index >= 0 && index < node.points.length) {
              sendPick(select, ctx, node.points[index].label);
            }
          }
        : null,
  );
}

// --- src/nodes/data_table.dart ---
Widget renderDataTable(DataTableNode node, NodeContext ctx) {
  final select = node.select;
  final isChatCard =
      ctx.view.contains('/apps/ino') &&
      node.from.trim().isNotEmpty &&
      !isDigitalBrainSourceName(node.from);
  return TablePreviewCard(
    source: cardSource(node.from),
    width: isChatCard ? 560 : double.infinity,
    visibleRows: isChatCard ? 8 : 25,
    data: TableData(
      title: node.title,
      columns: [
        for (final (i, column) in node.columns.indexed)
          TableColumn(column, numeric: isNumericTableColumn(node.rows, i)),
      ],
      rows: node.rows,
      from: node.from,
      sourceNeuronUri: node.sourceNeuronUri,
    ),
    state: node.rows.isEmpty ? TableState.empty : TableState.ready,
    onSelectRow: ctx.interactive && select != null
        ? (rowIndex) {
            if (rowIndex >= 0 && rowIndex < node.rows.length) {
              final row = node.rows[rowIndex];
              final firstCell = row.isNotEmpty ? row.first : '$rowIndex';
              sendPick(select, ctx, firstCell);
            }
          }
        : null,
  );
}

// --- src/nodes/live_chart_view.dart ---
Widget renderLiveChartView(LiveChartViewNode node, NodeContext ctx) {
  final props = LiveChartProps.fromJson(ctx.childProps);
  if (!liveChartKinds.contains(props.kind)) {
    return Semantics(
      label: props.automationName ?? props.title,
      child: Text(
        'Unknown chart kind "${props.kind}" (${liveChartKinds.join(', ')})',
      ),
    );
  }
  return Semantics(
    container: true,
    explicitChildNodes: true,
    label:
        props.automationName ?? (props.title.isEmpty ? node.key : props.title),
    child: renderChart(
      ChartNode(
        chartKind: props.kind,
        title: props.title,
        points: node.points,
        comparePoints: null,
        seriesName: '',
        compareName: '',
        sourceNeuronUri: null,
        from: 'DigitalBrain',
        prefix: '',
        select: null,
      ),
      ctx,
    ),
  );
}

