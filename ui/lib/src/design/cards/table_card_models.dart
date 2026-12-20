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

const _months = [
  'jan',
  'feb',
  'mar',
  'apr',
  'may',
  'jun',
  'jul',
  'aug',
  'sep',
  'oct',
  'nov',
  'dec',
];

const int kQuickFilterRowThreshold = 8;

Comparable<Object> _sortValue(String text, TableColumn col) {
  if (col.numeric) {
    return double.tryParse(text.replaceAll(RegExp(r'[^0-9.\-]'), '')) ?? 0;
  }
  if (col.date) {
    final m = RegExp(r'(\d+)\s+([A-Za-z]{3})').firstMatch(text);
    if (m == null) return 0;
    return _months.indexOf(m.group(2)!.toLowerCase()) * 40 +
        int.parse(m.group(1)!);
  }
  return text.toLowerCase();
}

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

