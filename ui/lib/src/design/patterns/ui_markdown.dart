import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:gpt_markdown/gpt_markdown.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';

/// Shared Markdown renderer consolidating all [GptMarkdown] call sites with
/// Apple-dark `#1C1C1E` fenced code blocks (11 px radius, language header,
/// 1-click Copy, monospace `c.textStrong`) and `url_launcher` link handling.
class UiMarkdown extends StatelessWidget {
  const UiMarkdown(
    this.text, {
    super.key,
    this.style,
    this.onLinkTap,
  });

  final String text;
  final TextStyle? style;
  final void Function(String url, String title)? onLinkTap;

  static Future<void> _defaultLinkTap(String url, String title) async {
    final uri = Uri.tryParse(url.trim());
    if (uri == null) return;
    if (uri.scheme != 'http' &&
        uri.scheme != 'https' &&
        uri.scheme != 'mailto') {
      return;
    }
    await launchUrl(uri, mode: LaunchMode.externalApplication);
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final c = UiColors.of(context);
    final textTheme = theme.textTheme;
    final headingColor = c.textStrong;
    final baseStyle =
        style ??
        textTheme.bodyMedium?.copyWith(
          color: c.textBody,
          fontFamily: 'Inter',
        );

    return GptMarkdownTheme(
      gptThemeData: GptMarkdownThemeData(
        brightness: theme.brightness,
        h1: textTheme.headlineSmall?.copyWith(
          color: headingColor,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        h2: textTheme.titleLarge?.copyWith(
          color: headingColor,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        h3: textTheme.titleMedium?.copyWith(
          color: headingColor,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        h4: textTheme.titleSmall?.copyWith(
          color: headingColor,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        h5: textTheme.bodyLarge?.copyWith(
          color: headingColor,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        h6: textTheme.bodyMedium?.copyWith(
          color: headingColor,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        hrLineColor: c.borderHairline,
        highlightColor: c.surfaceSunk,
      ),
      child: GptMarkdown(
        text,
        style: baseStyle,
        onLinkTap: onLinkTap ?? _defaultLinkTap,
        codeBuilder: (context, name, code, closed) =>
            _UiMarkdownCodeBlock(language: name, code: code),
      ),
    );
  }
}

class _UiMarkdownCodeBlock extends StatefulWidget {
  const _UiMarkdownCodeBlock({
    required this.language,
    required this.code,
  });

  final String language;
  final String code;

  @override
  State<_UiMarkdownCodeBlock> createState() => _UiMarkdownCodeBlockState();
}

class _UiMarkdownCodeBlockState extends State<_UiMarkdownCodeBlock> {
  bool _copied = false;

  Future<void> _copy() async {
    await Clipboard.setData(ClipboardData(text: widget.code));
    if (!mounted) return;
    setState(() => _copied = true);
    Future<void>.delayed(const Duration(seconds: 2), () {
      if (mounted) setState(() => _copied = false);
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = c.isDark ? const Color(0xFF1C1C1E) : c.surfaceSunk;
    final lang = widget.language.trim().isEmpty
        ? 'code'
        : widget.language.trim();

    return Container(
      margin: const EdgeInsets.symmetric(vertical: 8),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(11),
        border: Border.all(color: c.borderHairline),
      ),
      clipBehavior: Clip.antiAlias,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
            decoration: BoxDecoration(
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              children: [
                Text(
                  lang,
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w500,
                    color: c.textMuted,
                  ),
                ),
                const Spacer(),
                Semantics(
                  button: true,
                  label: _copied ? 'Copied' : 'Copy code',
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      behavior: HitTestBehavior.opaque,
                      onTap: _copy,
                      child: Padding(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 2,
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Icon(
                              _copied ? LucideIcons.check : LucideIcons.copy,
                              size: 12,
                              color: _copied ? c.done : c.textMuted,
                            ),
                            const SizedBox(width: 4),
                            Text(
                              _copied ? 'Copied' : 'Copy',
                              style: UiType.textStyle(
                                11.5,
                                weight: FontWeight.w500,
                                color: _copied ? c.done : c.textMuted,
                              ),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
              ],
            ),
          ),
          SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            padding: const EdgeInsets.all(12),
            child: SelectableText(
              widget.code,
              style: TextStyle(
                fontFamily: 'monospace',
                fontSize: 12.5,
                height: 1.5,
                color: c.textStrong,
              ),
            ),
          ),
        ],
      ),
    );
  }
}
