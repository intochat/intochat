import 'package:flutter/semantics.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_heading.dart';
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

  String _sortStateLabel(int columnIndex) {
    if (sortColumn != columnIndex) return 'not sorted';
    return sortAscending ? 'sorted ascending' : 'sorted descending';
  }

  String _sortArrow(int columnIndex) {
    if (sortColumn != columnIndex) return '↕';
    return sortAscending ? '↑' : '↓';
  }

  Widget _buildHeaderRow(IcThemeData t) {
    return Semantics(
      role: SemanticsRole.row,
      container: true,
      explicitChildNodes: true,
      child: Container(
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
                    ? Semantics(
                        role: SemanticsRole.columnHeader,
                        header: true,
                        container: true,
                        label: '${columns[c]}, ${_sortStateLabel(c)}',
                        child: NakedButton(
                          onPressed: () => onSortColumn!(c),
                          builder: (_, state, _) {
                            final style = t.type.caption.copyWith(
                              color: state.isHovered
                                  ? t.colors.ink
                                  : t.colors.inkMuted,
                            );
                            return Row(
                              mainAxisSize: MainAxisSize.min,
                              children: [
                                Flexible(
                                  child: ExcludeSemantics(
                                    child: Text(
                                      columns[c],
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                      style: style,
                                    ),
                                  ),
                                ),
                                ExcludeSemantics(
                                  child: Text(
                                    ' ${_sortArrow(c)}',
                                    style: style,
                                  ),
                                ),
                              ],
                            );
                          },
                        ),
                      )
                    : Semantics(
                        role: SemanticsRole.columnHeader,
                        header: true,
                        container: true,
                        child: Text(
                          columns[c],
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: t.type.caption.copyWith(
                            color: t.colors.inkMuted,
                          ),
                        ),
                      ),
              ),
          ],
        ),
      ),
    );
  }

  Widget _buildCellRow(IcThemeData t, int rowIndex) {
    final row = rows[rowIndex];
    return Row(
      children: [
        for (var c = 0; c < row.length; c++)
          Expanded(
            child: _buildCell(
              t,
              value: row[c],
              columnIndex: c,
              columnHeader: c < columns.length ? columns[c] : null,
            ),
          ),
      ],
    );
  }

  Widget _buildCell(
    IcThemeData t, {
    required String value,
    required int columnIndex,
    required String? columnHeader,
  }) {
    final text = Text(
      value,
      maxLines: 1,
      overflow: TextOverflow.ellipsis,
      style: columnIndex == 0
          ? t.type.bodyStrong.copyWith(fontSize: 12)
          : _numericCellPattern.hasMatch(value.trim())
          ? t.type.codeInline.copyWith(fontSize: 12)
          : t.type.body.copyWith(fontSize: 12),
    );
    if (columnHeader != null && columnHeader.isNotEmpty) {
      return Semantics(
        role: SemanticsRole.cell,
        container: true,
        label: '$columnHeader: $value',
        child: ExcludeSemantics(child: text),
      );
    }
    return Semantics(role: SemanticsRole.cell, container: true, child: text);
  }

  Widget _buildDataRow(IcThemeData t, int i) {
    Widget buildRowContainer({
      Color backgroundColor = const Color(0x00000000),
      List<BoxShadow> boxShadow = const [],
    }) => Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p12,
        vertical: t.space.p8,
      ),
      decoration: BoxDecoration(
        color: backgroundColor,
        border: i > 0 ? Border(top: BorderSide(color: t.colors.border)) : null,
        boxShadow: boxShadow,
      ),
      child: _buildCellRow(t, i),
    );

    if (onSelectRow == null) {
      return Semantics(
        role: SemanticsRole.row,
        container: true,
        explicitChildNodes: true,
        child: buildRowContainer(),
      );
    }

    return Semantics(
      role: SemanticsRole.row,
      container: true,
      child: NakedButton(
        onPressed: () => onSelectRow!(i),
        builder: (_, state, _) => buildRowContainer(
          backgroundColor: state.isHovered
              ? t.colors.overlayHover
              : const Color(0x00000000),
          boxShadow: state.isFocused ? t.focusRing : const [],
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final hasGrid = columns.isNotEmpty || rows.isNotEmpty;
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
              child: IcHeading(text: title, level: 3, style: t.type.bodyStrong),
            ),
          if (hasGrid)
            Semantics(
              role: SemanticsRole.table,
              container: true,
              explicitChildNodes: true,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  if (columns.isNotEmpty) _buildHeaderRow(t),
                  for (var i = 0; i < rows.length; i++) _buildDataRow(t, i),
                ],
              ),
            ),
          if (rows.isEmpty)
            Padding(
              padding: EdgeInsets.all(t.space.p16),
              child: Text('No rows', style: t.type.bodyMuted),
            ),
        ],
      ),
    );
  }
}
