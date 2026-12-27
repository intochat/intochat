import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';

final class IcCodeBlock extends StatelessWidget {
  const IcCodeBlock({
    super.key,
    required this.code,
    this.language = 'text',
    this.title,
    this.allowCopy = true,
    this.maxHeight = 360,
  });

  final String code;
  final String language;
  final String? title;
  final bool allowCopy;
  final double maxHeight;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: EdgeInsets.symmetric(
              horizontal: t.space.p12,
              vertical: t.space.p6,
            ),
            decoration: BoxDecoration(
              border: Border(bottom: BorderSide(color: t.colors.border)),
            ),
            child: Row(
              children: [
                Expanded(
                  child: Text(
                    title?.isNotEmpty == true ? title! : language,
                    style: t.type.monoSmall,
                  ),
                ),
                if (allowCopy)
                  IcIconButton(
                    icon: 'copy',
                    tooltip: 'Copy code',
                    size: 26,
                    onPressed: () =>
                        unawaited(Clipboard.setData(ClipboardData(text: code))),
                  ),
              ],
            ),
          ),
          ConstrainedBox(
            constraints: BoxConstraints(maxHeight: maxHeight),
            child: SingleChildScrollView(
              padding: EdgeInsets.all(t.space.p12),
              child: Text(code, style: t.type.mono),
            ),
          ),
        ],
      ),
    );
  }
}

final class IcMarkdown extends StatelessWidget {
  const IcMarkdown({super.key, required this.text});

  final String text;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final lines = text.replaceAll('\r\n', '\n').split('\n');
    final widgets = <Widget>[];
    var inCode = false;
    var codeLang = 'text';
    final codeBuf = StringBuffer();

    for (final line in lines) {
      if (line.trimLeft().startsWith('```')) {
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
      if (trimmed.isEmpty) {
        widgets.add(const SizedBox(height: 4));
      } else if (trimmed.startsWith('### ')) {
        widgets.add(Text(trimmed.substring(4), style: t.type.h3));
      } else if (trimmed.startsWith('## ')) {
        widgets.add(Text(trimmed.substring(3), style: t.type.h2));
      } else if (trimmed.startsWith('# ')) {
        widgets.add(Text(trimmed.substring(2), style: t.type.h1));
      } else if (trimmed.startsWith('- ') || trimmed.startsWith('* ')) {
        widgets.add(
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            spacing: 8,
            children: [
              Text('•', style: t.type.body.copyWith(color: t.colors.accent)),
              Expanded(child: _InlineFormattedText(trimmed.substring(2))),
            ],
          ),
        );
      } else {
        widgets.add(_InlineFormattedText(line));
      }
    }
    if (inCode && codeBuf.isNotEmpty) {
      widgets.add(
        IcCodeBlock(code: codeBuf.toString().trimRight(), language: codeLang),
      );
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: 4,
      children: widgets,
    );
  }
}

final class _InlineFormattedText extends StatelessWidget {
  const _InlineFormattedText(this.source);
  final String source;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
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
            style: t.type.body.copyWith(fontWeight: FontWeight.w600),
          ),
        );
      }
      cursor = m.end;
    }
    if (cursor < source.length) {
      spans.add(TextSpan(text: source.substring(cursor)));
    }
    return Text.rich(TextSpan(style: t.type.body, children: spans));
  }
}

@immutable
final class IcApprovalRow {
  const IcApprovalRow({
    required this.label,
    required this.oldValue,
    required this.newValue,
    this.warn = false,
  });

  final String label;
  final String oldValue;
  final String newValue;
  final bool warn;
}

final class IcApprovalCard extends StatelessWidget {
  const IcApprovalCard({
    super.key,
    required this.title,
    required this.summary,
    required this.rows,
    required this.status,
    this.onApprove,
    this.onReject,
  });

  final String title;
  final String summary;
  final List<IcApprovalRow> rows;
  final String status;
  final VoidCallback? onApprove;
  final VoidCallback? onReject;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final lower = status.toLowerCase();
    final tone = switch (lower) {
      'approved' => IcStatusTone.done,
      'rejected' || 'denied' || 'error' => IcStatusTone.fault,
      _ => IcStatusTone.thinking,
    };

    return Container(
      padding: EdgeInsets.all(t.space.p14),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.borderStrong),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p10,
        children: [
          Row(
            children: [
              Expanded(child: Text(title, style: t.type.h3)),
              IcStatusPill(label: status, tone: tone),
            ],
          ),
          if (summary.isNotEmpty) Text(summary, style: t.type.bodyMuted),
          for (final row in rows)
            Row(
              spacing: t.space.p8,
              children: [
                Text(row.label, style: t.type.caption),
                Expanded(
                  child: Text(
                    row.oldValue.isEmpty
                        ? row.newValue
                        : '${row.oldValue} → ${row.newValue}',
                    style: t.type.monoSmall.copyWith(
                      color: row.warn ? t.colors.fault : t.colors.ink,
                    ),
                  ),
                ),
              ],
            ),
          if (lower == 'pending' && (onApprove != null || onReject != null))
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              spacing: t.space.p8,
              children: [
                if (onReject != null)
                  IcButton(
                    label: 'Decline',
                    tone: IcButtonTone.danger,
                    size: IcControlSize.sm,
                    onPressed: onReject,
                  ),
                if (onApprove != null)
                  IcButton(
                    label: 'Approve',
                    tone: IcButtonTone.primary,
                    size: IcControlSize.sm,
                    onPressed: onApprove,
                  ),
              ],
            ),
        ],
      ),
    );
  }
}
