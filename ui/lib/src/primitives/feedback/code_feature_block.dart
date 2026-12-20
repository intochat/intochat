import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';

part 'code_feature_block_highlight.dart';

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
