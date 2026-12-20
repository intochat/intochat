import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../core/inline_table_query.dart';
import '../../generated/node_commands.dart';
import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../feedback/empty_and_error_nodes.dart';
import '../node_context.dart';
part 'query_table_view_draw.dart';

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

