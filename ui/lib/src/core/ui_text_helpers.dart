enum ReceiptOutcomeKind { positive, negative, neutral }

ReceiptOutcomeKind parseReceiptOutcome(String status) =>
    switch (status.trim().toLowerCase()) {
      'positive' => ReceiptOutcomeKind.positive,
      'negative' => ReceiptOutcomeKind.negative,
      _ => ReceiptOutcomeKind.neutral,
    };

String? formatReceiptRoute(String? activeVennHeadId, String selectedRoute) {
  final head = activeVennHeadId?.trim();
  final route = selectedRoute.trim();
  final hasHead = head != null && head.isNotEmpty;
  final hasRoute = route.isNotEmpty && route != 'none';
  if (hasHead && hasRoute) return '$head -> $route';
  if (hasHead) return head;
  if (hasRoute) return route;
  return null;
}

List<String> splitInlineCodeSpans(String text) => text.split('`');

final RegExp _thousandsGroupingRe = RegExp(r'\B(?=(\d{3})+(?!\d))');
final RegExp _digitRe = RegExp(r'\d');
final RegExp _nonNumericCharRe = RegExp(r'[^0-9.\-]');
final RegExp _dayMonthRe = RegExp(r'(\d+)\s+([A-Za-z]{3})');

const List<String> _monthAbbreviations = [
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

String formatWholeNumberWithCommas(double v) =>
    v.round().toString().replaceAllMapped(_thousandsGroupingRe, (_) => ',');

bool containsDigit(String text) => _digitRe.hasMatch(text);

Comparable<Object> tableCellSortKey(
  String text, {
  required bool numeric,
  required bool date,
}) {
  if (numeric) {
    return double.tryParse(text.replaceAll(_nonNumericCharRe, '')) ?? 0;
  }
  if (date) {
    final m = _dayMonthRe.firstMatch(text);
    if (m == null) return 0;
    return _monthAbbreviations.indexOf(m.group(2)!.toLowerCase()) * 40 +
        int.parse(m.group(1)!);
  }
  return text.toLowerCase();
}

String normalizeSearchQuery(String raw) => raw.trim().toLowerCase();

bool matchesSearchQuery(Iterable<String> fields, String normalizedQuery) {
  if (normalizedQuery.isEmpty) return true;
  for (final field in fields) {
    if (field.toLowerCase().contains(normalizedQuery)) return true;
  }
  return false;
}

bool isGenericBrainSource(String from) {
  final trimmed = from.trim();
  return trimmed.isEmpty || trimmed == 'DigitalBrain';
}

bool isSvgUri(Uri uri) => uri.path.toLowerCase().endsWith('.svg');

String lowercaseText(String text) => text.toLowerCase();
