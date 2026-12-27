import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcDataTable extends StatelessWidget {
  const IcDataTable({
    super.key,
    required this.title,
    required this.columns,
    required this.rows,
    this.onSelectRow,
  });

  final String title;
  final List<String> columns;
  final List<List<String>> rows;
  final ValueChanged<int>? onSelectRow;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (title.isNotEmpty)
            Padding(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p14,
                vertical: t.space.p10,
              ),
              child: Text(title, style: t.type.h3),
            ),
          if (columns.isNotEmpty)
            Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p14,
                vertical: t.space.p8,
              ),
              decoration: BoxDecoration(
                color: t.colors.recessed,
                border: Border(
                  top: BorderSide(color: t.colors.border),
                  bottom: BorderSide(color: t.colors.border),
                ),
              ),
              child: Row(
                children: [
                  for (final col in columns)
                    Expanded(
                      child: Text(
                        col,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: t.type.caption.copyWith(
                          fontWeight: FontWeight.w600,
                          color: t.colors.ink,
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
                    horizontal: t.space.p14,
                    vertical: t.space.p10,
                  ),
                  decoration: BoxDecoration(
                    color: state.isHovered
                        ? t.colors.recessed
                        : const Color(0x00000000),
                    border: i > 0
                        ? Border(top: BorderSide(color: t.colors.border))
                        : null,
                  ),
                  child: Row(
                    children: [
                      for (final cell in rows[i])
                        Expanded(
                          child: Text(
                            cell,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: t.type.body,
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
