part of 'code_feature_block.dart';

extension _UiCodeFeatureBlockHighlight on _UiCodeFeatureBlockState {
  static const _gherkinSteps = <String>{'Given', 'When', 'Then', 'And', 'But'};

  static const _codeKeywords = <String>{
    'abstract',
    'async',
    'await',
    'bool',
    'break',
    'case',
    'class',
    'const',
    'continue',
    'default',
    'double',
    'else',
    'enum',
    'extends',
    'false',
    'final',
    'for',
    'if',
    'implements',
    'import',
    'in',
    'init',
    'int',
    'interface',
    'is',
    'namespace',
    'new',
    'null',
    'override',
    'private',
    'public',
    'record',
    'required',
    'return',
    'sealed',
    'static',
    'string',
    'String',
    'switch',
    'true',
    'using',
    'var',
    'void',
    'when',
    'while',
    'with',
  };

  static final RegExp _tokenPattern = RegExp(
    r'("(?:\\.|[^"\\])*"|'
    r"'(?:\\.|[^'\\])*'|"
    r'//.*$|'
    r'#.*$|'
    r'@[A-Za-z0-9_.-]+|'
    r'\b\d+(?:\.\d+)?\b|'
    r'\b[A-Za-z_][A-Za-z0-9_]*\b)',
  );

  List<TextSpan> _highlightLine(
    String line,
    String lang,
    UiColors c,
    TextStyle baseStyle,
  ) {
    final trimmedLeft = line.trimLeft();
    final indentLen = line.length - trimmedLeft.length;
    final indent = line.substring(0, indentLen);

    if (lang == 'gherkin' || lang == 'feature') {
      if (trimmedLeft.startsWith('#')) {
        return [
          TextSpan(
            text: line,
            style: baseStyle.copyWith(color: c.textMuted),
          ),
        ];
      }
      if (trimmedLeft.startsWith('@')) {
        return [
          TextSpan(
            text: line,
            style: baseStyle.copyWith(
              color: c.accentCopy,
              fontWeight: FontWeight.w600,
            ),
          ),
        ];
      }
      if (trimmedLeft.startsWith('|')) {
        return [
          TextSpan(
            text: line,
            style: baseStyle.copyWith(color: c.textBody),
          ),
        ];
      }
      for (final heading in _UiCodeFeatureBlockState._gherkinHeadings) {
        if (trimmedLeft.startsWith(heading)) {
          final rest = trimmedLeft.substring(heading.length);
          return [
            if (indent.isNotEmpty) TextSpan(text: indent, style: baseStyle),
            TextSpan(
              text: heading,
              style: baseStyle.copyWith(
                color: c.accentCopy,
                fontWeight: FontWeight.w700,
              ),
            ),
            TextSpan(
              text: rest,
              style: baseStyle.copyWith(
                color: c.textStrong,
                fontWeight: FontWeight.w600,
              ),
            ),
          ];
        }
      }
      for (final step in _gherkinSteps) {
        if (trimmedLeft == step || trimmedLeft.startsWith('$step ')) {
          final rest = trimmedLeft.substring(step.length);
          return [
            if (indent.isNotEmpty) TextSpan(text: indent, style: baseStyle),
            TextSpan(
              text: step,
              style: baseStyle.copyWith(
                color: c.done,
                fontWeight: FontWeight.w700,
              ),
            ),
            ..._highlightGenericTokens(rest, c, baseStyle),
          ];
        }
      }
    }

    return _highlightGenericTokens(line, c, baseStyle);
  }

  List<TextSpan> _highlightGenericTokens(
    String text,
    UiColors c,
    TextStyle baseStyle,
  ) {
    if (text.isEmpty) return [TextSpan(text: text, style: baseStyle)];
    final spans = <TextSpan>[];
    var cursor = 0;
    for (final m in _tokenPattern.allMatches(text)) {
      if (m.start > cursor) {
        spans.add(
          TextSpan(text: text.substring(cursor, m.start), style: baseStyle),
        );
      }
      final tok = m.group(0)!;
      TextStyle tokStyle = baseStyle;
      if (tok.startsWith('//') || tok.startsWith('#')) {
        tokStyle = baseStyle.copyWith(color: c.textMuted);
      } else if (tok.startsWith('"') || tok.startsWith("'")) {
        tokStyle = baseStyle.copyWith(color: c.done);
      } else if (tok.startsWith('@')) {
        tokStyle = baseStyle.copyWith(color: c.working);
      } else if (_codeKeywords.contains(tok)) {
        tokStyle = baseStyle.copyWith(
          color: c.accentCopy,
          fontWeight: FontWeight.w600,
        );
      } else if (RegExp(r'^\d').hasMatch(tok)) {
        tokStyle = baseStyle.copyWith(color: c.working);
      }
      spans.add(TextSpan(text: tok, style: tokStyle));
      cursor = m.end;
    }
    if (cursor < text.length) {
      spans.add(TextSpan(text: text.substring(cursor), style: baseStyle));
    }
    return spans;
  }
}
