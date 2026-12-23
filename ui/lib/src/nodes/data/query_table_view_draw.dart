part of 'query_table_view.dart';

Widget _draw(
  BuildContext context,
  QueryTableViewNode node,
  NodeContext ctx,
  TextEditingController filterCtrl,
) {
  final props = QueryTableProps.fromJson(ctx.childProps);
  final live = props.isEnabled && ctx.interactive;
  final titles = {for (final c in props.columns) c.id: c.title};
  final shown = _shown(node, props);
  final selectedId = props.selectedRowId ?? node.selectedRowId;
  final pages = shown.total == 0
      ? 1
      : (shown.total + node.pageSize - 1) ~/ node.pageSize;
  final error = node.error;

  Widget buildRow(BuildContext context, ShownTableRow row, int index) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final isSelected = row.id != null && row.id == selectedId;
    final zebra = index.isOdd
        ? c.surfaceSunk.withValues(alpha: 0.35)
        : Colors.transparent;
    final rowContent = ConstrainedBox(
      constraints: BoxConstraints(minHeight: tokens.rowTableHeight),
      child: Padding(
        padding: EdgeInsets.symmetric(
          vertical: ((tokens.rowTableHeight - 26) / 2).clamp(5.0, 12.0),
          horizontal: tokens.controlPadXMd,
        ),
        child: Row(
          children: [
            for (var i = 0; i < row.cells.length; i++)
              Expanded(
                child: Text(
                  row.cells[i],
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: i == 0 || isSelected
                        ? FontWeight.w500
                        : FontWeight.w400,
                    color: i == 0 || isSelected ? c.textStrong : c.textBody,
                    tnum: true,
                  ),
                ),
              ),
          ],
        ),
      ),
    );

    if (row.id case final id?) {
      return Semantics(
        key: ValueKey('${node.key}/row/$id'),
        button: true,
        selected: isSelected,
        child: Material(
          color: isSelected ? c.accentTint : zebra,
          child: InkWell(
            hoverColor: c.hoverOverlay,
            splashColor: Colors.transparent,
            highlightColor: c.selectedOverlay,
            onTap: live
                ? () => ctx.act('.', 'control.selectRow', {'rowId': id})
                : null,
            child: DecoratedBox(
              decoration: BoxDecoration(
                border: Border(
                  top: BorderSide(color: c.borderHairline, width: 0.75),
                ),
              ),
              child: rowContent,
            ),
          ),
        ),
      );
    }
    return DecoratedBox(
      decoration: BoxDecoration(
        color: zebra,
        border: Border(top: BorderSide(color: c.borderHairline, width: 0.75)),
      ),
      child: rowContent,
    );
  }

  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: controlNameOf(props.automationName, props.title, node.key),
    enabled: props.isEnabled,
    child: LayoutBuilder(
      builder: (context, constraints) {
        final c = UiColors.of(context);
        final boundedHeight =
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
        final Widget rowsWidget;
        if (!shown.loaded) {
          rowsWidget = Padding(
            padding: const EdgeInsets.all(16),
            child: Text(
              'Not loaded',
              key: ValueKey('${node.key}/notLoaded'),
              style: UiType.textStyle(13, color: c.textMuted),
            ),
          );
        } else if (shown.rows.isEmpty) {
          rowsWidget = Padding(
            padding: const EdgeInsets.all(20),
            child: Center(
              child: Text(
                'No rows',
                style: UiType.textStyle(13, color: c.textMuted),
              ),
            ),
          );
        } else if (boundedHeight) {
          rowsWidget = ListView.builder(
            key: ValueKey('${node.key}/rows'),
            itemCount: shown.rows.length,
            itemBuilder: (context, index) =>
                buildRow(context, shown.rows[index], index),
          );
        } else {
          rowsWidget = Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              for (var i = 0; i < shown.rows.length; i++)
                buildRow(context, shown.rows[i], i),
            ],
          );
        }

        final tableCard = DecoratedBox(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiRadius.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: ClipRRect(
            borderRadius: BorderRadius.circular(UiRadius.card),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
              children: [
                if (shown.columnIds.isNotEmpty)
                  Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 4,
                    ),
                    color: c.surfaceSunk,
                    child: Row(
                      children: [
                        for (final id in shown.columnIds)
                          Expanded(
                            child: Align(
                              alignment: Alignment.centerLeft,
                              child: UiMixButton.preset(
                                key: ValueKey('${node.key}/sort/$id'),
                                label:
                                    '${titles[id] ?? id}'
                                    '${node.sortBy == id ? (node.descending ? ' ↓' : ' ↑') : ''}',
                                style: UiMixButtonStyle.ghost,
                                compact: true,
                                onPressed: live
                                    ? () => ctx.act('.', 'control.sort', {
                                        'column': id,
                                      })
                                    : null,
                              ),
                            ),
                          ),
                      ],
                    ),
                  ),
                if (boundedHeight) Expanded(child: rowsWidget) else rowsWidget,
              ],
            ),
          ),
        );

        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
          spacing: 10,
          children: [
            Row(
              children: [
                if (props.title.isNotEmpty) ...[
                  Expanded(
                    child: Text(
                      props.title,
                      style: UiType.displayStyle(
                        15,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  const SizedBox(width: 12),
                ],
                Expanded(
                  flex: props.title.isNotEmpty ? 1 : 2,
                  child: UiMixField(
                    label: '',
                    controller: filterCtrl,
                    fieldKey: ValueKey('${node.key}/filter'),
                    placeholder: 'Filter rows…',
                    leadingIcon: 'search',
                    clearable: true,
                    enabled: live,
                    onSubmitted: (text) =>
                        ctx.act('.', 'control.filter', {'text': text}),
                  ),
                ),
              ],
            ),
            if (error != null)
              ErrorLineView(
                node: ErrorLineNode(what: error, detail: null, action: null),
                ctx: ctx,
              )
            else if (boundedHeight)
              Expanded(child: tableCard)
            else
              tableCard,
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              children: [
                UiMixIconButton(
                  key: ValueKey('${node.key}/previous'),
                  icon: LucideIcons.chevronLeft,
                  tooltip: 'Previous page',
                  onPressed: live && node.page > 1
                      ? () => ctx.act('.', 'control.page', {
                          'number': node.page - 1,
                        })
                      : null,
                ),
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 8),
                  child: Text(
                    '${node.page} / $pages',
                    style: UiType.textStyle(
                      12.5,
                      color: c.textMuted,
                      tnum: true,
                    ),
                  ),
                ),
                UiMixIconButton(
                  key: ValueKey('${node.key}/next'),
                  icon: LucideIcons.chevronRight,
                  tooltip: 'Next page',
                  onPressed: live && node.page < pages
                      ? () => ctx.act('.', 'control.page', {
                          'number': node.page + 1,
                        })
                      : null,
                ),
              ],
            ),
          ],
        );
      },
    ),
  );
}
