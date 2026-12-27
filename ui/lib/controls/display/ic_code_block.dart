import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// CodeBlock & DiffViewer with +/- semantic line highlighting (UI Kit V8 Page 08).
final class IcCodeBlock extends StatelessWidget {
  const IcCodeBlock({
    super.key,
    required this.code,
    this.language = 'text',
    this.title,
    this.allowCopy = true,
    this.maxHeight = 360,
    this.isDiff = false,
  });

  final String code;
  final String language;
  final String? title;
  final bool allowCopy;
  final double maxHeight;
  final bool isDiff;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final diffMode = isDiff || language.toLowerCase().contains('diff');
    final lines = code.replaceAll('\r\n', '\n').split('\n');

    return Container(
      padding: EdgeInsets.all(t.space.p10),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p4,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(4, 0, 4, 4),
            child: Row(
              children: [
                Expanded(
                  child: Text(
                    title?.isNotEmpty == true ? title! : language,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption.copyWith(color: t.colors.inkMuted),
                  ),
                ),
                if (allowCopy)
                  NakedButton(
                    onPressed: () =>
                        unawaited(Clipboard.setData(ClipboardData(text: code))),
                    builder: (_, state, _) => Text(
                      'Copy',
                      style: t.type.captionStrong.copyWith(
                        color: state.isHovered
                            ? t.colors.accentHover
                            : t.colors.accent,
                      ),
                    ),
                  ),
              ],
            ),
          ),
          ConstrainedBox(
            constraints: BoxConstraints(maxHeight: maxHeight),
            child: SingleChildScrollView(
              child: diffMode
                  ? Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      spacing: 3,
                      children: [
                        for (final line in lines) _DiffLine(line: line),
                      ],
                    )
                  : Padding(
                      padding: const EdgeInsets.symmetric(horizontal: 4),
                      child: Text(code, style: t.type.codeInline),
                    ),
            ),
          ),
        ],
      ),
    );
  }
}

final class _DiffLine extends StatelessWidget {
  const _DiffLine({required this.line});

  final String line;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final isDel = line.startsWith('- ');
    final isAdd = line.startsWith('+ ');
    final bg = isDel
        ? t.colors.faultSoft
        : isAdd
        ? t.colors.doneSoft
        : const Color(0x00000000);
    final fg = isDel
        ? t.colors.fault
        : isAdd
        ? t.colors.done
        : t.colors.inkSecondary;

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(t.radii.bar),
      ),
      child: Text(
        line,
        style: t.type.codeInline.copyWith(fontSize: 12, color: fg),
      ),
    );
  }
}
