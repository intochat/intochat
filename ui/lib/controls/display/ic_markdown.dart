import 'package:flutter/semantics.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_code_block.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_heading.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcMarkdown extends StatelessWidget {
  const IcMarkdown({super.key, required this.text, this.editorial = false});

  final String text;
  final bool editorial;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final lines = text.replaceAll('\r\n', '\n').split('\n');
    final widgets = <Widget>[];
    final bulletItems = <Widget>[];
    var inCode = false;
    var codeLang = 'text';
    final codeBuf = StringBuffer();

    void flushBullets() {
      if (bulletItems.isEmpty) return;
      widgets.add(
        Semantics(
          role: SemanticsRole.list,
          explicitChildNodes: true,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            spacing: editorial ? 6 : 4,
            children: List<Widget>.of(bulletItems),
          ),
        ),
      );
      bulletItems.clear();
    }

    for (final line in lines) {
      if (line.trimLeft().startsWith('```')) {
        flushBullets();
        if (!inCode) {
          inCode = true;
          codeLang = line.trimLeft().substring(3).trim();
          if (codeLang.isEmpty) codeLang = 'text';
          codeBuf.clear();
        } else {
          inCode = false;
          widgets.add(
            IcCodeBlock(
              code: codeBuf.toString().trimRight(),
              language: codeLang,
            ),
          );
        }
        continue;
      }
      if (inCode) {
        codeBuf.writeln(line);
        continue;
      }
      final trimmed = line.trim();
      if (trimmed.startsWith('- ') || trimmed.startsWith('* ')) {
        bulletItems.add(
          Semantics(
            role: SemanticsRole.listItem,
            container: true,
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 8,
              children: [
                ExcludeSemantics(
                  child: Text(
                    '•',
                    style: t.type.body.copyWith(color: t.colors.accent),
                  ),
                ),
                Expanded(
                  child: _InlineFormattedText(
                    trimmed.substring(2),
                    editorial: editorial,
                  ),
                ),
              ],
            ),
          ),
        );
        continue;
      }
      flushBullets();
      if (trimmed.isEmpty) {
        widgets.add(const SizedBox(height: 4));
      } else if (trimmed.startsWith('### ')) {
        widgets.add(IcHeading(text: trimmed.substring(4), level: 3));
      } else if (trimmed.startsWith('## ')) {
        widgets.add(IcHeading(text: trimmed.substring(3), level: 2));
      } else if (trimmed.startsWith('# ')) {
        widgets.add(
          IcHeading(
            text: trimmed.substring(2),
            level: 1,
            style: editorial ? t.type.editorialTitle : t.type.h1,
          ),
        );
      } else if (trimmed.startsWith('> ')) {
        widgets.add(
          Row(
            crossAxisAlignment: CrossAxisAlignment.center,
            spacing: t.space.p8,
            children: [
              Container(
                width: 3,
                height: 16,
                decoration: BoxDecoration(
                  color: t.colors.accent,
                  borderRadius: BorderRadius.circular(t.radii.bar),
                ),
              ),
              Expanded(
                child: Text(
                  trimmed.substring(2),
                  style: t.type.caption.copyWith(color: t.colors.inkMuted),
                ),
              ),
            ],
          ),
        );
      } else {
        widgets.add(_InlineFormattedText(line, editorial: editorial));
      }
    }
    flushBullets();
    if (inCode && codeBuf.isNotEmpty) {
      widgets.add(
        IcCodeBlock(code: codeBuf.toString().trimRight(), language: codeLang),
      );
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: editorial ? 6 : 4,
      children: widgets,
    );
  }
}

/// Framed Newsreader editorial Markdown card (UI Kit V8 Page 08).
final class IcMarkdownProse extends StatelessWidget {
  const IcMarkdownProse({super.key, required this.text});

  final String text;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p14),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: IcMarkdown(text: text, editorial: true),
    );
  }
}

final class _InlineFormattedText extends StatelessWidget {
  const _InlineFormattedText(this.source, {required this.editorial});

  final String source;
  final bool editorial;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final baseStyle = editorial ? t.type.editorialBody : t.type.body;
    final spans = <InlineSpan>[];
    final pattern = RegExp(r'`([^`]+)`|\*\*([^*]+)\*\*');
    var cursor = 0;
    for (final m in pattern.allMatches(source)) {
      if (m.start > cursor) {
        spans.add(TextSpan(text: source.substring(cursor, m.start)));
      }
      if (m.group(1) != null) {
        spans.add(
          TextSpan(
            text: m.group(1),
            style: t.type.monoSmall.copyWith(
              color: t.colors.ink,
              backgroundColor: t.colors.recessed,
            ),
          ),
        );
      } else if (m.group(2) != null) {
        spans.add(
          TextSpan(
            text: m.group(2),
            style: baseStyle.copyWith(fontWeight: FontWeight.w600),
          ),
        );
      }
      cursor = m.end;
    }
    if (cursor < source.length) {
      spans.add(TextSpan(text: source.substring(cursor)));
    }
    return Text.rich(TextSpan(style: baseStyle, children: spans));
  }
}
