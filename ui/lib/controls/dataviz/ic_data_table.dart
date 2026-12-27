import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final _numericCellPattern = RegExp(r'^[\d.,+\-\$€£\s]+(?:ms|s|%|KB|MB|GB)?$');

final class IcDataTable extends StatelessWidget {
  const IcDataTable({
    super.key,
    required this.title,
    required this.columns,
    required this.rows,
    this.onSelectRow,
    this.sortColumn,
    this.sortAscending = true,
    this.onSortColumn,
  });

  final String title;
  final List<String> columns;
  final List<List<String>> rows;
  final ValueChanged<int>? onSelectRow;
  final int? sortColumn;
  final bool sortAscending;
  final ValueChanged<int>? onSortColumn;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (title.isNotEmpty)
            Padding(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p12,
                vertical: t.space.p8,
              ),
              child: Text(title, style: t.type.bodyStrong),
            ),
          if (columns.isNotEmpty)
            Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p12,
                vertical: t.space.p8,
              ),
              decoration: BoxDecoration(
                border: Border(
                  top: title.isNotEmpty
                      ? BorderSide(color: t.colors.border)
                      : BorderSide.none,
                  bottom: BorderSide(color: t.colors.border),
                ),
              ),
              child: Row(
                children: [
                  for (var c = 0; c < columns.length; c++)
                    Expanded(
                      child: onSortColumn != null
                          ? NakedButton(
                              onPressed: () => onSortColumn!(c),
                              builder: (_, state, _) => Text(
                                sortColumn == c
                                    ? '${columns[c]} ${sortAscending ? '↑' : '↓'}'
                                    : '${columns[c]} ↕',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: t.type.caption.copyWith(
                                  color: state.isHovered
                                      ? t.colors.ink
                                      : t.colors.inkMuted,
                                ),
                              ),
                            )
                          : Text(
                              columns[c],
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: t.type.caption.copyWith(
                                color: t.colors.inkMuted,
                              ),
                            ),
                    ),
                ],
              ),
            ),
          if (rows.isEmpty)
            Padding(
              padding: EdgeInsets.all(t.space.p16),
              child: Text('No rows', style: t.type.bodyMuted),
            )
          else
            for (var i = 0; i < rows.length; i++)
              NakedButton(
                enabled: onSelectRow != null,
                onPressed: onSelectRow != null ? () => onSelectRow!(i) : null,
                builder: (_, state, _) => Container(
                  padding: EdgeInsets.symmetric(
                    horizontal: t.space.p12,
                    vertical: t.space.p8,
                  ),
                  decoration: BoxDecoration(
                    color: state.isHovered
                        ? t.colors.overlayHover
                        : const Color(0x00000000),
                    border: i > 0
                        ? Border(top: BorderSide(color: t.colors.border))
                        : null,
                    boxShadow: state.isFocused ? t.focusRing : const [],
                  ),
                  child: Row(
                    children: [
                      for (var c = 0; c < rows[i].length; c++)
                        Expanded(
                          child: Text(
                            rows[i][c],
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: c == 0
                                ? t.type.bodyStrong.copyWith(fontSize: 12)
                                : _numericCellPattern.hasMatch(
                                    rows[i][c].trim(),
                                  )
                                ? t.type.codeInline.copyWith(fontSize: 12)
                                : t.type.body.copyWith(fontSize: 12),
                          ),
                        ),
                    ],
                  ),
                ),
              ),
        ],
      ),
    );
  }
}
