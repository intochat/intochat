import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcPropertyGrid extends StatelessWidget {
  const IcPropertyGrid({super.key, required this.entries, this.title});

  final List<PropertyGridRowUiModel> entries;
  final String? title;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p6,
        children: [
          if (title != null && title!.isNotEmpty)
            Text(title!, style: t.type.bodyStrong),
          for (final row in entries)
            Row(
              spacing: t.space.p8,
              children: [
                Text(row.label, style: t.type.caption),
                Expanded(
                  child: Text(
                    row.value,
                    textAlign: TextAlign.right,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.codeInline.copyWith(fontSize: 12),
                  ),
                ),
                if (row.badge != null && row.badge!.isNotEmpty)
                  IcBadge(label: row.badge!),
                if (row.copyable)
                  IcIconButton(
                    icon: 'copy',
                    tooltip: 'Copy ${row.label}',
                    size: 24,
                    onPressed: () => unawaited(
                      Clipboard.setData(ClipboardData(text: row.value)),
                    ),
                  ),
              ],
            ),
        ],
      ),
    );
  }
}
