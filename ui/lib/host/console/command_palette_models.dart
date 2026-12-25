part of 'command_palette.dart';

class CommandPaletteSessionRef {
  const CommandPaletteSessionRef({
    required this.id,
    required this.title,
    this.preview,
    this.updatedAtLabel,
  });

  final String id;
  final String title;
  final String? preview;
  final String? updatedAtLabel;
}

class CommandPaletteFileRef {
  const CommandPaletteFileRef({
    required this.path,
    required this.name,
    this.sizeLabel,
    this.mimeType,
  });

  final String path;
  final String name;
  final String? sizeLabel;
  final String? mimeType;
}

class CommandPaletteInstallTarget {
  const CommandPaletteInstallTarget({
    required this.owner,
    required this.app,
    required this.source,
  });

  final String owner;
  final String app;
  final String source;

  String get slug => '$owner/$app';
}

class CommandPaletteAction {
  const CommandPaletteAction({
    required this.id,
    required this.label,
    required this.icon,
    required this.onRun,
    this.shortcut,
  });

  final String id;
  final String label;
  final IconData icon;
  final String? shortcut;
  final VoidCallback onRun;
}

class CommandPaletteEntry {
  const CommandPaletteEntry({
    required this.id,
    required this.label,
    required this.kind,
    required this.icon,
    required this.onRun,
    this.section = 'Pinned',
    this.detail,
    this.shortcut,
    this.appId,
    this.accentHex,
    this.onShiftEnter,
  });

  final String id;
  final String label;
  final String kind;
  final String section;
  final String? detail;
  final String? shortcut;
  final IconData icon;
  final VoidCallback onRun;
  final String? appId;
  final String? accentHex;
  final VoidCallback? onShiftEnter;
}

final _slugPattern = RegExp(
  r'^([a-zA-Z0-9][a-zA-Z0-9._-]*)/([a-zA-Z0-9][a-zA-Z0-9._-]*)$',
);

CommandPaletteInstallTarget? parsePaletteInstallTarget(String raw) {
  final trimmed = raw.trim();
  if (trimmed.isEmpty) return null;
  final uri = Uri.tryParse(trimmed);
  if (uri != null &&
      (uri.scheme == 'https' || uri.scheme == 'http') &&
      uri.host.toLowerCase() == 'intochat.io') {
    final segs = uri.pathSegments.where((s) => s.isNotEmpty).toList();
    if (segs.length == 3 && segs[0].toLowerCase() == 'a') {
      final slug = '${segs[1]}/${segs[2]}';
      if (_slugPattern.hasMatch(slug)) {
        return CommandPaletteInstallTarget(
          owner: segs[1],
          app: segs[2],
          source: trimmed,
        );
      }
    }
    return null;
  }
  final match = _slugPattern.firstMatch(trimmed);
  if (match == null) return null;
  return CommandPaletteInstallTarget(
    owner: match.group(1)!,
    app: match.group(2)!,
    source: trimmed,
  );
}

double? evaluateConsoleExpression(String raw) {
  final src = raw.trim();
  if (src.isEmpty) return null;
  final parser = _CalcParser(src);
  final value = parser.parseExpression();
  if (value == null || !parser.isAtEnd || !value.isFinite) return null;
  return value;
}

String formatConsoleNumber(double value) {
  if (value == value.roundToDouble()) return value.toInt().toString();
  final fixed = value.toStringAsFixed(6);
  return fixed.replaceFirst(RegExp(r'\.?0+$'), '');
}

class _CalcParser {
  _CalcParser(this.s);
  final String s;
  int i = 0;

  bool get isAtEnd {
    _skipWs();
    return i >= s.length;
  }

  void _skipWs() {
    while (i < s.length && (s[i] == ' ' || s[i] == '\t')) {
      i++;
    }
  }

  double? parseExpression() {
    final first = _parseTerm();
    if (first == null) return null;
    var left = first;
    while (true) {
      _skipWs();
      if (i >= s.length) break;
      final op = s[i];
      if (op != '+' && op != '-') break;
      i++;
      final right = _parseTerm();
      if (right == null) return null;
      left = op == '+' ? left + right : left - right;
    }
    return left;
  }

  double? _parseTerm() {
    final first = _parseUnary();
    if (first == null) return null;
    var left = first;
    while (true) {
      _skipWs();
      if (i >= s.length) break;
      final op = s[i];
      if (op != '*' && op != '/' && op != '%') break;
      i++;
      final right = _parseUnary();
      if (right == null) return null;
      if ((op == '/' || op == '%') && right == 0) return null;
      left = op == '*'
          ? left * right
          : op == '/'
          ? left / right
          : left % right;
    }
    return left;
  }

  double? _parseUnary() {
    _skipWs();
    if (i < s.length && (s[i] == '+' || s[i] == '-')) {
      final neg = s[i++] == '-';
      final val = _parseUnary();
      return val == null ? null : (neg ? -val : val);
    }
    return _parsePrimary();
  }

  double? _parsePrimary() {
    _skipWs();
    if (i >= s.length) return null;
    if (s[i] == '(') {
      i++;
      final val = parseExpression();
      _skipWs();
      if (val == null || i >= s.length || s[i] != ')') return null;
      i++;
      return val;
    }
    final start = i;
    var hasDot = false;
    while (i < s.length) {
      final code = s.codeUnitAt(i);
      if (code >= 48 && code <= 57) {
        i++;
      } else if (s[i] == '.' && !hasDot) {
        hasDot = true;
        i++;
      } else {
        break;
      }
    }
    if (i == start) return null;
    return double.tryParse(s.substring(start, i));
  }
}
