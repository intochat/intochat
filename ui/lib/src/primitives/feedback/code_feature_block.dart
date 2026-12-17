import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';

/// Structured code and Gherkin `.feature` viewer (`FigCraft`
/// `Display/CodeFeatureBlock`, `DESIGN.md` §3.1).
///
/// Styled exclusively with [UiType.codeStyle] (`Inter` + tabular figures — zero
/// `JetBrainsMono`), supporting Gherkin, C#, Dart, and JSON token highlighting,
/// tabular line numbers, bounded scroll height, and one-click clipboard copy.
final class UiCodeFeatureBlock extends StatefulWidget {
  const UiCodeFeatureBlock({
    super.key,
    required this.code,
    this.language = 'text',
    this.title,
    this.showLineNumbers = true,
    this.allowCopy = true,
    this.maxHeight = 360,
    this.automationName,
  });

  final String code;
  final String language;
  final String? title;
  final bool showLineNumbers;
  final bool allowCopy;
  final double maxHeight;
  final String? automationName;

  @override
  State<UiCodeFeatureBlock> createState() => _UiCodeFeatureBlockState();
}

class _UiCodeFeatureBlockState extends State<UiCodeFeatureBlock> {
  bool _copied = false;

  Future<void> _copy() async {
    await Clipboard.setData(ClipboardData(text: widget.code));
    if (!mounted) return;
    setState(() => _copied = true);
    unawaited(
      Future<void>.delayed(const Duration(seconds: 2), () {
        if (mounted) setState(() => _copied = false);
      }),
    );
  }

  static const _gherkinHeadings = <String>{
    'Feature:',
    'Background:',
    'Rule:',
    'Scenario:',
    'Scenario Outline:',
    'Scenario Template:',
    'Examples:',
    'Scenarios:',
  };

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
      for (final heading in _gherkinHeadings) {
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

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final lang = widget.language.trim().toLowerCase();
    final displayTitle = (widget.title ?? '').trim().isNotEmpty
        ? widget.title!.trim()
        : (lang.isEmpty || lang == 'text' ? 'Source' : lang);
    final lines = widget.code.replaceAll('\r\n', '\n').split('\n');
    final lineDigits = lines.length.toString().length.clamp(2, 5);
    final baseStyle = UiType.codeStyle(12, color: c.textBody, height: 1.5);
    final lineNumStyle = UiType.codeStyle(12, color: c.textSubtle, height: 1.5);
    final effectiveMaxHeight = widget.maxHeight.clamp(120.0, 1400.0);
    final semanticsLabel = (widget.automationName ?? '').trim().isNotEmpty
        ? widget.automationName!.trim()
        : displayTitle;

    return Semantics(
      container: true,
      label: semanticsLabel,
      child: Container(
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(color: c.borderHairline),
        ),
        clipBehavior: Clip.antiAlias,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
              decoration: BoxDecoration(
                color: c.surfaceElevated,
                border: Border(bottom: BorderSide(color: c.borderHairline)),
              ),
              child: Row(
                children: [
                  Icon(LucideIcons.fileCode, size: 14, color: c.accent),
                  const SizedBox(width: 6),
                  Expanded(
                    child: Text(
                      displayTitle,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  if (lang.isNotEmpty) ...[
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 6,
                        vertical: 2,
                      ),
                      decoration: BoxDecoration(
                        color: c.surfaceSunk,
                        borderRadius: BorderRadius.circular(tokens.xs),
                        border: Border.all(color: c.borderHairline),
                      ),
                      child: Text(
                        lang.toUpperCase(),
                        style: UiType.textStyle(
                          11.5,
                          weight: FontWeight.w600,
                          color: c.textMuted,
                        ),
                      ),
                    ),
                  ],
                  if (widget.allowCopy) ...[
                    const SizedBox(width: 8),
                    InkWell(
                      onTap: _copy,
                      borderRadius: BorderRadius.circular(tokens.xs),
                      child: Padding(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 4,
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Icon(
                              _copied ? LucideIcons.check : LucideIcons.copy,
                              size: 13,
                              color: _copied ? c.done : c.textMuted,
                            ),
                            const SizedBox(width: 4),
                            Text(
                              _copied ? 'Copied' : 'Copy',
                              style: UiType.textStyle(
                                11.5,
                                weight: FontWeight.w600,
                                color: _copied ? c.done : c.textMuted,
                              ),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ],
                ],
              ),
            ),
            ConstrainedBox(
              constraints: BoxConstraints(maxHeight: effectiveMaxHeight),
              child: SingleChildScrollView(
                primary: false,
                padding: const EdgeInsets.all(12),
                child: SingleChildScrollView(
                  primary: false,
                  scrollDirection: Axis.horizontal,
                  child: SelectableText.rich(
                    TextSpan(
                      children: [
                        for (var i = 0; i < lines.length; i++) ...[
                          if (i > 0) const TextSpan(text: '\n'),
                          if (widget.showLineNumbers)
                            TextSpan(
                              text: '${'${i + 1}'.padLeft(lineDigits)}  ',
                              style: lineNumStyle,
                            ),
                          ..._highlightLine(lines[i], lang, c, baseStyle),
                        ],
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
