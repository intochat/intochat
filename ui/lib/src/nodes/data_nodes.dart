import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../core/inline_table_query.dart';
import '../design/cards/chart_card.dart';
import '../design/cards/table_card.dart';
import '../generated/node_commands.dart';
import '../primitives/button.dart';
import '../primitives/field.dart';
import '../primitives/icon_button.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import '../theme/wire_node_values.dart';
import 'feedback_nodes.dart';
import 'node_common.dart';
import 'node_context.dart';
import 'wire_widget_mappers.dart';

// --- src/nodes/chart.dart ---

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

// --- src/nodes/query_table_view.dart ---
Widget renderQueryTableView(QueryTableViewNode node, NodeContext ctx) =>
    _QueryTable(node: node, ctx: ctx);

class _QueryTable extends StatefulWidget {
  const _QueryTable({required this.node, required this.ctx});

  final QueryTableViewNode node;
  final NodeContext ctx;

  @override
  State<_QueryTable> createState() => _QueryTableState();
}

class _QueryTableState extends State<_QueryTable> {
  bool _asked = false;
  late final TextEditingController _filterCtrl = TextEditingController(
    text: widget.node.filter,
  );

  @override
  void initState() {
    super.initState();
    _askIfNotLoaded();
  }

  @override
  void didUpdateWidget(_QueryTable old) {
    super.didUpdateWidget(old);
    if (old.node.filter != widget.node.filter &&
        _filterCtrl.text != widget.node.filter) {
      _filterCtrl.text = widget.node.filter;
    }
    _askIfNotLoaded();
  }

  @override
  void dispose() {
    _filterCtrl.dispose();
    super.dispose();
  }

  void _askIfNotLoaded() {
    final node = widget.node;
    if (_asked || node.loaded || !widget.ctx.interactive) return;
    if (QueryTableProps.fromJson(widget.ctx.childProps).rows != null) return;
    _asked = true;
    final page = node.page < 1 ? 1 : node.page;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) actQueryTablePage(widget.ctx, '.', number: page);
    });
  }

  @override
  Widget build(BuildContext context) =>
      _draw(context, widget.node, widget.ctx, _filterCtrl);
}

/// The rows a table draws: the page the neuron read, or the props' inline
/// rows through the neuron's query.
({List<String> columnIds, List<ShownTableRow> rows, int total, bool loaded})
_shown(QueryTableViewNode node, QueryTableProps props) {
  final inline = props.rows;
  if (inline == null) {
    return (
      columnIds: node.columnIds,
      rows: [for (final cells in node.rows) (id: null, cells: cells)],
      total: node.total,
      loaded: node.loaded,
    );
  }
  final columnIds = [for (final c in props.columns) c.id];
  final shown = queryInlineRows(
    inline,
    columnIds,
    filter: node.filter,
    sortBy: node.sortBy,
    descending: node.descending,
    page: node.page,
    pageSize: node.pageSize,
  );
  return (
    columnIds: columnIds,
    rows: shown.rows,
    total: shown.total,
    loaded: true,
  );
}

Widget _draw(
  BuildContext context,
  QueryTableViewNode node,
  NodeContext ctx,
  TextEditingController filterCtrl,
) {
  final props = QueryTableProps.fromJson(ctx.childProps);
  final live = props.isEnabled && ctx.interactive;
  final titles = {for (final c in props.columns) c.id: c.title};
  final shown = _shown(node, props);
  final selectedId = props.selectedRowId ?? node.selectedRowId;
  final pages = shown.total == 0
      ? 1
      : (shown.total + node.pageSize - 1) ~/ node.pageSize;
  final error = node.error;

  Widget buildRow(BuildContext context, ShownTableRow row, int index) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final isSelected = row.id != null && row.id == selectedId;
    final zebra = index.isOdd ? c.surfaceSunk.withValues(alpha: 0.35) : Colors.transparent;
    final rowContent = ConstrainedBox(
      constraints: BoxConstraints(minHeight: tokens.rowTableHeight),
      child: Padding(
        padding: EdgeInsets.symmetric(
          vertical: ((tokens.rowTableHeight - 26) / 2).clamp(5.0, 12.0),
          horizontal: tokens.controlPadXMd,
        ),
        child: Row(
          children: [
            for (var i = 0; i < row.cells.length; i++)
              Expanded(
                child: Text(
                  row.cells[i],
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: i == 0 || isSelected
                        ? FontWeight.w500
                        : FontWeight.w400,
                    color: i == 0 || isSelected ? c.textStrong : c.textBody,
                    tnum: true,
                  ),
                ),
              ),
          ],
        ),
      ),
    );

    if (row.id case final id?) {
      return Semantics(
        key: ValueKey('${node.key}/row/$id'),
        button: true,
        selected: isSelected,
        child: Material(
          color: isSelected ? c.accentTint : zebra,
          child: InkWell(
            hoverColor: c.hoverOverlay,
            splashColor: Colors.transparent,
            highlightColor: c.selectedOverlay,
            onTap: live
                ? () => actQueryTableSelectRow(ctx, '.', rowId: id)
                : null,
            child: DecoratedBox(
              decoration: BoxDecoration(
                border: Border(
                  top: BorderSide(color: c.borderHairline, width: 0.75),
                ),
              ),
              child: rowContent,
            ),
          ),
        ),
      );
    }
    return DecoratedBox(
      decoration: BoxDecoration(
        color: zebra,
        border: Border(top: BorderSide(color: c.borderHairline, width: 0.75)),
      ),
      child: rowContent,
    );
  }

  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: controlNameOf(props.automationName, props.title, node.key),
    enabled: props.isEnabled,
    child: LayoutBuilder(
      builder: (context, constraints) {
        final c = UiColors.of(context);
        final boundedHeight =
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
        final Widget rowsWidget;
        if (!shown.loaded) {
          rowsWidget = Padding(
            padding: const EdgeInsets.all(16),
            child: Text(
              'Not loaded',
              key: ValueKey('${node.key}/notLoaded'),
              style: UiType.textStyle(13, color: c.textMuted),
            ),
          );
        } else if (shown.rows.isEmpty) {
          rowsWidget = Padding(
            padding: const EdgeInsets.all(20),
            child: Center(
              child: Text(
                'No rows',
                style: UiType.textStyle(13, color: c.textMuted),
              ),
            ),
          );
        } else if (boundedHeight) {
          rowsWidget = ListView.builder(
            key: ValueKey('${node.key}/rows'),
            itemCount: shown.rows.length,
            itemBuilder: (context, index) =>
                buildRow(context, shown.rows[index], index),
          );
        } else {
          rowsWidget = Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              for (var i = 0; i < shown.rows.length; i++)
                buildRow(context, shown.rows[i], i),
            ],
          );
        }

        final tableCard = DecoratedBox(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiRadius.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: ClipRRect(
            borderRadius: BorderRadius.circular(UiRadius.card),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
              children: [
                if (shown.columnIds.isNotEmpty)
                  Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 4,
                    ),
                    color: c.surfaceSunk,
                    child: Row(
                      children: [
                        for (final id in shown.columnIds)
                          Expanded(
                            child: Align(
                              alignment: Alignment.centerLeft,
                              child: UiMixButton.preset(
                                key: ValueKey('${node.key}/sort/$id'),
                                label:
                                    '${titles[id] ?? id}'
                                    '${node.sortBy == id ? (node.descending ? ' ↓' : ' ↑') : ''}',
                                style: UiMixButtonStyle.ghost,
                                compact: true,
                                onPressed: live
                                    ? () => actQueryTableSort(
                                        ctx,
                                        '.',
                                        column: id,
                                      )
                                    : null,
                              ),
                            ),
                          ),
                      ],
                    ),
                  ),
                if (boundedHeight) Expanded(child: rowsWidget) else rowsWidget,
              ],
            ),
          ),
        );

        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
          spacing: 10,
          children: [
            Row(
              children: [
                if (props.title.isNotEmpty) ...[
                  Expanded(
                    child: Text(
                      props.title,
                      style: UiType.displayStyle(
                        15,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  const SizedBox(width: 12),
                ],
                Expanded(
                  flex: props.title.isNotEmpty ? 1 : 2,
                  child: UiMixField(
                    label: '',
                    controller: filterCtrl,
                    fieldKey: ValueKey('${node.key}/filter'),
                    placeholder: 'Filter rows…',
                    leadingIcon: 'search',
                    clearable: true,
                    enabled: live,
                    onSubmitted: (text) =>
                        actQueryTableFilter(ctx, '.', text: text),
                  ),
                ),
              ],
            ),
            if (error != null)
              ErrorLineView(
                node: ErrorLineNode(what: error, detail: null, action: null),
                ctx: ctx,
              )
            else if (boundedHeight)
              Expanded(child: tableCard)
            else
              tableCard,
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              children: [
                UiMixIconButton(
                  key: ValueKey('${node.key}/previous'),
                  icon: LucideIcons.chevronLeft,
                  tooltip: 'Previous page',
                  onPressed: live && node.page > 1
                      ? () => actQueryTablePage(ctx, '.', number: node.page - 1)
                      : null,
                ),
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 8),
                  child: Text(
                    '${node.page} / $pages',
                    style: UiType.textStyle(
                      12.5,
                      color: c.textMuted,
                      tnum: true,
                    ),
                  ),
                ),
                UiMixIconButton(
                  key: ValueKey('${node.key}/next'),
                  icon: LucideIcons.chevronRight,
                  tooltip: 'Next page',
                  onPressed: live && node.page < pages
                      ? () => actQueryTablePage(ctx, '.', number: node.page + 1)
                      : null,
                ),
              ],
            ),
          ],
        );
      },
    ),
  );
}
