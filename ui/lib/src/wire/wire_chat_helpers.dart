import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

final RegExp _stallTimeoutPattern = RegExp(
  r'timed?\s*out|timeout|took too long|stalled|stall\b|response did not arrive on time|deadline exceeded|IsAlwaysInterleave',
  caseSensitive: false,
);

final RegExp _whitespacePattern = RegExp(r'\s+');

final RegExp _turnKeyPattern = RegExp(
  r'^(?:turn|voice|transcript|said)[:/_-]([A-Za-z0-9_-]+)',
  caseSensitive: false,
);

final RegExp _toolWordSeparator = RegExp(r'[_-]+');

const _knownToolLabels = <String, (String, String)>{
  'tools_search': ('Searching tools…', 'Searched tools'),
  'tool_search': ('Searching tools…', 'Searched tools'),
  'screen_compose': ('Composing screen…', 'Composed screen'),
  'compose_screen': ('Composing screen…', 'Composed screen'),
  'web_search': ('Searching the web…', 'Searched the web'),
  'search_web': ('Searching the web…', 'Searched the web'),
  'memory_search': ('Searching memory…', 'Searched memory'),
  'file_read': ('Reading file…', 'Read file'),
  'file_write': ('Writing file…', 'Wrote file'),
  'shell_exec': ('Running command…', 'Ran command'),
  'list_records': ('Listing records…', 'Listed records'),
};

bool isCloudSparkModelChoice(ModelChoice choice) {
  final id = choice.id.toLowerCase();
  final label = choice.label.toLowerCase();
  return id == 'auto' ||
      id.contains('spark') ||
      id.startsWith('intochat/') ||
      label.contains('free spark') ||
      label.contains('intochat cloud');
}

bool isAutoModelId(String modelId) => modelId.toLowerCase() == 'auto';

bool isAutoOrSparkModelId(String? modelId) =>
    modelId == 'auto' || modelId == 'intochat/spark-free';

String? findFreeSparkModelId(List<ModelChoice>? models) {
  if (models == null) return null;
  for (final choice in models) {
    final id = choice.id.toLowerCase();
    final label = choice.label.toLowerCase();
    if (id.contains('spark') || label.contains('free spark')) {
      return choice.id;
    }
  }
  return null;
}

bool matchesSlashQuery(String rawText, String command, String description) {
  final q = rawText.substring(1).trim().toLowerCase();
  if (q.isEmpty) return true;
  return command.toLowerCase().contains(q) ||
      description.toLowerCase().contains(q);
}

bool isStallOrTimeoutMessage(String combined) =>
    _stallTimeoutPattern.hasMatch(combined);

String normalizeTranscriptText(String text) =>
    text.trim().toLowerCase().replaceAll(_whitespacePattern, ' ');

String? extractTranscriptTurnKey(String id) {
  final trimmed = id.trim();
  if (trimmed.isEmpty) return null;
  return _turnKeyPattern.firstMatch(trimmed)?.group(1)?.toLowerCase();
}

String normalizeMessageRoleKey(String role) => role.trim().toLowerCase();

bool isNoneRoute(String route) => route == 'none';

String formatWireActivityLabel(String rawTitle, {required bool running}) {
  final trimmed = rawTitle.trim();
  if (trimmed.isEmpty) return running ? 'Working…' : 'Completed step';
  if (trimmed.contains(' ') && !trimmed.contains('_')) {
    return running && !trimmed.endsWith('…') && !trimmed.endsWith('...')
        ? '$trimmed…'
        : trimmed;
  }
  final norm = trimmed.toLowerCase();
  final tail = norm.contains('.') ? norm.split('.').last : norm;
  final known = _knownToolLabels[norm] ?? _knownToolLabels[tail];
  if (known != null) return running ? known.$1 : known.$2;

  final words = tail.split(_toolWordSeparator).where((w) => w.isNotEmpty);
  if (words.isEmpty) return trimmed;
  final verb = running ? _gerund(words.first) : _capitalize(words.first);
  final rest = words.skip(1).join(' ');
  final phrase = rest.isEmpty ? verb : '$verb $rest';
  return running ? '$phrase…' : phrase;
}

String _capitalize(String w) =>
    w.isEmpty ? w : '${w[0].toUpperCase()}${w.substring(1)}';

String _gerund(String v) {
  if (v.isEmpty) return 'Working';
  if (v.endsWith('ing')) return _capitalize(v);
  if (v.endsWith('e') && !v.endsWith('ee') && v.length > 2) {
    return '${_capitalize(v.substring(0, v.length - 1))}ing';
  }
  return '${_capitalize(v)}ing';
}
