part of 'table_card.dart';

enum TableState { loading, ready, empty, error }

class TableColumn {
  const TableColumn(
    this.label, {
    this.numeric = false,
    this.date = false,
    this.flex = 3,
  });

  final String label;

  final bool numeric;

  final bool date;
  final int flex;
}

const int kQuickFilterRowThreshold = 8;

class TableData {
  const TableData({
    required this.title,
    required this.columns,
    required this.rows,
    required this.from,
    this.emptyText = 'Nothing matches.',
    this.errorText = 'Something stopped the lookup. Nothing changed.',
    this.sourceNeuronUri,
  });

  final String title;
  final List<TableColumn> columns;
  final List<List<String>> rows;

  final String from;
  final String emptyText;
  final String errorText;
  final String? sourceNeuronUri;
}
