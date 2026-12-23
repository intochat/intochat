part of 'table_card.dart';

extension _TableCardBody on _TablePreviewCardState {
  Widget _buildBody(
    UiColors c,
    UiTokens tokens,
    TableData d,
    List<(int, List<String>)> shown,
    int filteredCount,
    int totalCount,
    String query,
  ) {
    Widget cell(String text, TableColumn col, {bool head = false}) {
      final hasDigits = col.numeric || col.date || RegExp(r'\d').hasMatch(text);
      return Expanded(
        flex: col.flex,
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 6),
          child: Text(
            text,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            textAlign: col.numeric ? TextAlign.right : TextAlign.left,
            style: head
                ? UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  )
                : UiType.textStyle(13, color: c.textStrong, tnum: hasDigits),
          ),
        ),
      );
    }

    Widget head(int i, TableColumn col) {
      final on = _sortCol == i;
      final label = Text(
        col.label,
        maxLines: 1,
        overflow: TextOverflow.ellipsis,
        style: UiType.textStyle(
          11.5,
          weight: on ? FontWeight.w700 : FontWeight.w600,
          color: on ? c.textStrong : c.textMuted,
        ),
      );
      return Expanded(
        flex: col.flex,
        child: Semantics(
          button: true,
          label: 'Sort by ${col.label}',
          child: Stop(
            onActivate: () => _sortBy(i),
            builder: (context, v) => GestureDetector(
              key: ValueKey('table_sort_header_$i'),
              behavior: HitTestBehavior.opaque,
              onTap: () => _sortBy(i),
              child: MouseRegion(
                cursor: SystemMouseCursors.click,
                child: SelectionRing(
                  on: v.selected,
                  radius: UiTokens.of(context).xs,
                  child: Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 6),
                    child: Row(
                      mainAxisAlignment: col.numeric
                          ? MainAxisAlignment.end
                          : MainAxisAlignment.start,
                      children: [
                        Flexible(child: label),
                        if (on) ...[
                          const SizedBox(width: 3),
                          Icon(
                            _desc ? LucideIcons.arrowDown : LucideIcons.arrowUp,
                            size: 12,
                            color: c.textStrong,
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ),
      );
    }

    return switch (widget.state) {
      TableState.loading => Column(
        children: [
          for (var i = 0; i < 4; i++)
            Container(
              height: 34,
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 11),
              decoration: BoxDecoration(
                border: i == 0
                    ? null
                    : Border(top: BorderSide(color: c.borderHairline)),
              ),
              child: Row(
                children: [
                  for (final w in const [0.38, 0.22, 0.14])
                    Expanded(
                      child: FractionallySizedBox(
                        alignment: Alignment.centerLeft,
                        widthFactor: w / 0.38,
                        child: Container(
                          margin: const EdgeInsets.only(right: 16),
                          decoration: BoxDecoration(
                            color: c.surfaceSunk,
                            borderRadius: BorderRadius.circular(
                              UiTokens.of(context).xs,
                            ),
                          ),
                        ),
                      ),
                    ),
                ],
              ),
            ),
        ],
      ),
      TableState.empty => Padding(
        padding: const EdgeInsets.symmetric(vertical: 18, horizontal: 12),
        child: Row(
          children: [
            Icon(LucideIcons.searchX, size: 16, color: c.textMuted),
            const SizedBox(width: 10),
            Expanded(
              child: Text(
                d.emptyText,
                style: UiType.textStyle(14, color: c.textBody),
              ),
            ),
          ],
        ),
      ),
      TableState.error => Padding(
        padding: const EdgeInsets.symmetric(vertical: 14, horizontal: 12),
        child: Row(
          children: [
            Icon(LucideIcons.triangleAlert, size: 16, color: c.error),
            const SizedBox(width: 10),
            Expanded(
              child: Text(
                d.errorText,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w500,
                  color: c.textStrong,
                ),
              ),
            ),
            UiMixButton.preset(
              label: 'Try again',
              style: UiMixButtonStyle.secondary,
              compact: true,
              onPressed: widget.onRetry,
            ),
          ],
        ),
      ),
      TableState.ready => Column(
        children: [
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 8),
            color: c.surfaceSunk,
            child: Row(
              children: [
                for (final (i, col) in d.columns.indexed) head(i, col),
              ],
            ),
          ),
          if (shown.isEmpty)
            Padding(
              key: const ValueKey('table_empty_filter_state'),
              padding: const EdgeInsets.symmetric(vertical: 18, horizontal: 12),
              child: Row(
                children: [
                  Icon(LucideIcons.searchX, size: 16, color: c.textMuted),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'No rows match "${_filterController.text.trim()}".',
                      style: UiType.textStyle(13.5, color: c.textBody),
                    ),
                  ),
                  GestureDetector(
                    key: const ValueKey('table_clear_filter_action'),
                    onTap: _clearFilter,
                    child: MouseRegion(
                      cursor: SystemMouseCursors.click,
                      child: Text(
                        'Clear filter',
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w600,
                          color: c.accent,
                        ),
                      ),
                    ),
                  ),
                ],
              ),
            )
          else
            for (final (origIdx, r) in shown)
              MouseRegion(
                cursor: widget.onSelectRow != null
                    ? SystemMouseCursors.click
                    : MouseCursor.defer,
                onEnter: (_) => _rebuild(() => _hoverRow = origIdx),
                onExit: (_) => _rebuild(() => _hoverRow = null),
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: widget.onSelectRow == null
                      ? null
                      : () => widget.onSelectRow!(origIdx),
                  child: Container(
                    constraints: BoxConstraints(
                      minHeight: tokens.rowTableHeight - 4,
                    ),
                    padding: EdgeInsets.symmetric(
                      horizontal: 6,
                      vertical: ((tokens.rowTableHeight - 28) / 2).clamp(
                        5.0,
                        12.0,
                      ),
                    ),
                    decoration: BoxDecoration(
                      color: _hoverRow == origIdx ? c.hoverOverlay : null,
                      border: Border(top: BorderSide(color: c.borderHairline)),
                    ),
                    child: Row(
                      children: [
                        for (final (i, col) in d.columns.indexed)
                          cell(i < r.length ? r[i] : '', col),
                      ],
                    ),
                  ),
                ),
              ),
          if (query.isEmpty && totalCount > widget.visibleRows)
            Stop(
              onActivate: () => _rebuild(() => _all = !_all),
              builder: (context, v) => GestureDetector(
                onTap: () => _rebuild(() => _all = !_all),
                child: MouseRegion(
                  cursor: SystemMouseCursors.click,
                  child: Container(
                    width: double.infinity,
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 9,
                    ),
                    decoration: BoxDecoration(
                      color: v.selected ? c.accentTint : null,
                      border: Border(top: BorderSide(color: c.borderHairline)),
                    ),
                    child: Text(
                      _all ? 'Show fewer' : 'Show all $totalCount',
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w600,
                        color: c.accent,
                        tnum: true,
                      ),
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    };
  }
}
