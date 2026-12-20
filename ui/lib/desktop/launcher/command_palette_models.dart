part of 'command_palette.dart';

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

