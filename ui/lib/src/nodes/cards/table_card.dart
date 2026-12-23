import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/core/ui_text_helpers.dart';
import 'package:intochat_os_flutter_shell/src/primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

import 'card_shell.dart';

part 'table_card_models.dart';
part 'table_card_body.dart';

typedef TableCard = TablePreviewCard;

class TablePreviewCard extends StatefulWidget {
  const TablePreviewCard({
    super.key,
    required this.source,
    required this.data,
    required this.state,
    this.onOpen,
    this.onDownload,
    this.onRetry,
    this.onSort,
    this.onFilter,
    this.onCopyNeuronUri,
    this.onSelectRow,
    this.visibleRows = 6,
    this.width = 560,
  });

  final CardSource source;
  final TableData data;
  final TableState state;
  final VoidCallback? onOpen;
  final VoidCallback? onDownload;
  final VoidCallback? onRetry;
  final void Function(int? columnIndex, bool descending)? onSort;
  final ValueChanged<String>? onFilter;
  final ValueChanged<String>? onCopyNeuronUri;
  final ValueChanged<int>? onSelectRow;
  final int visibleRows;
  final double width;

  @override
  State<TablePreviewCard> createState() => _TablePreviewCardState();
}

class _TablePreviewCardState extends State<TablePreviewCard> {
  bool _all = false;
  int? _sortCol;
  bool _desc = false;
  int? _hoverRow;
  final TextEditingController _filterController = TextEditingController();
  final FocusNode _filterFocus = FocusNode();

  @override
  void initState() {
    super.initState();
    _filterFocus.addListener(_onFilterFocus);
  }

  void _onFilterFocus() {
    if (mounted) setState(() {});
  }

  @override
  void dispose() {
    _filterFocus.removeListener(_onFilterFocus);
    _filterFocus.dispose();
    _filterController.dispose();
    super.dispose();
  }

  void _sortBy(int i) {
    final col = widget.data.columns[i];
    final firstDesc = col.numeric || col.date;
    setState(() {
      if (_sortCol != i) {
        _sortCol = i;
        _desc = firstDesc;
      } else if (_desc == firstDesc) {
        _desc = !_desc;
      } else {
        _sortCol = null;
      }
    });
    widget.onSort?.call(_sortCol, _desc);
  }

  void _updateFilter(String value) {
    setState(() {});
    widget.onFilter?.call(value);
  }

  void _clearFilter() {
    _filterController.clear();
    _updateFilter('');
    _filterFocus.requestFocus();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final d = widget.data;
    final totalCount = d.rows.length;
    final showQuickFilter =
        widget.state == TableState.ready &&
        totalCount >= kQuickFilterRowThreshold;
    final query = normalizeSearchQuery(_filterController.text);

    final indexedRows = <(int, List<String>)>[
      for (final (origIdx, r) in d.rows.indexed)
        if (matchesSearchQuery(r, query)) (origIdx, r),
    ];

    final sc = _sortCol;
    if (sc != null && sc < d.columns.length) {
      final col = d.columns[sc];
      indexedRows.sort((a, b) {
        final av = sc < a.$2.length ? a.$2[sc] : '';
        final bv = sc < b.$2.length ? b.$2[sc] : '';
        final x = tableCellSortKey(
          av,
          numeric: col.numeric,
          date: col.date,
        ).compareTo(tableCellSortKey(bv, numeric: col.numeric, date: col.date));
        return _desc ? -x : x;
      });
    }
    final filteredCount = indexedRows.length;
    final shown = _all || query.isNotEmpty
        ? indexedRows
        : indexedRows.take(widget.visibleRows).toList();

    final Widget body = _buildBody(
      c,
      tokens,
      d,
      shown,
      filteredCount,
      totalCount,
      query,
    );

    final isGenericAppSource = isGenericBrainSource(d.from);
    final countLabel = query.isNotEmpty
        ? '$filteredCount of $totalCount rows'
        : isGenericAppSource
        ? '$totalCount ${totalCount == 1 ? 'row' : 'rows'}'
        : '$totalCount ${totalCount == 1 ? 'row' : 'rows'} from ${d.from}';
    final hasFooterActions =
        d.sourceNeuronUri != null ||
        widget.onDownload != null ||
        widget.onOpen != null;

    return CardShell(
      source: widget.source,
      width: widget.width,
      showSourceHeader: !isGenericAppSource,
      status: widget.state == TableState.loading
          ? CardChip(
              label: 'Looking up',
              fg: c.working,
              bg: c.workingBg,
              icon: const WorkingSpinner(size: 12),
            )
          : null,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (d.title.trim().isNotEmpty || widget.state == TableState.ready)
            Row(
              crossAxisAlignment: CrossAxisAlignment.end,
              children: [
                Expanded(
                  child: Text(
                    d.title,
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      15,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                if (widget.state == TableState.ready)
                  Text(
                    countLabel,
                    style: UiType.textStyle(
                      12.5,
                      color: c.textMuted,
                      tnum: true,
                    ),
                  ),
              ],
            ),
          if (showQuickFilter) ...[
            const SizedBox(height: 10),
            _buildFilterBox(c),
          ],
          const SizedBox(height: 10),
          ClipRRect(
            borderRadius: BorderRadius.circular(UiTokens.of(context).button),
            child: Container(
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(
                  UiTokens.of(context).button,
                ),
                border: Border.all(color: c.borderHairline),
              ),
              child: body,
            ),
          ),
          if (widget.state == TableState.ready && hasFooterActions) ...[
            const SizedBox(height: 12),
            Wrap(
              alignment: WrapAlignment.end,
              spacing: 8,
              runSpacing: 8,
              children: [
                if (d.sourceNeuronUri != null)
                  UiMixButton.preset(
                    label: 'Copy URI',
                    style: UiMixButtonStyle.secondary,
                    iconData: LucideIcons.copy,
                    compact: true,
                    onPressed: () {
                      final uri = d.sourceNeuronUri!;
                      Clipboard.setData(ClipboardData(text: uri));
                      widget.onCopyNeuronUri?.call(uri);
                    },
                  ),
                if (widget.onDownload != null)
                  UiMixButton.preset(
                    label: 'Download CSV',
                    style: UiMixButtonStyle.secondary,
                    iconData: LucideIcons.download,
                    compact: true,
                    onPressed: widget.onDownload,
                  ),
                if (widget.onOpen != null)
                  UiMixButton.preset(
                    label: 'Open in Sheets',
                    style: UiMixButtonStyle.secondary,
                    iconData: LucideIcons.grid3x3,
                    compact: true,
                    onPressed: widget.onOpen,
                  ),
              ],
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildFilterBox(UiColors c) {
    final focused = _filterFocus.hasFocus;
    final hasText = _filterController.text.isNotEmpty;
    return Stack(
      clipBehavior: Clip.none,
      children: [
        if (focused)
          Positioned(
            left: -3,
            top: -3,
            right: -3,
            bottom: -3,
            child: IgnorePointer(
              child: DecoratedBox(
                decoration: BoxDecoration(
                  borderRadius: BorderRadius.circular(
                    UiTokens.of(context).button + 3,
                  ),
                  border: Border.all(color: c.ring, width: 3),
                ),
              ),
            ),
          ),
        Container(
          key: const ValueKey('table_quick_filter_box'),
          height: 34,
          padding: const EdgeInsets.symmetric(horizontal: 10),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiTokens.of(context).button),
            border: Border.all(color: focused ? c.accent : c.borderInput),
          ),
          child: Row(
            children: [
              Icon(LucideIcons.search, size: 14, color: c.textMuted),
              const SizedBox(width: 8),
              Expanded(
                child: CallbackShortcuts(
                  bindings: {
                    if (hasText)
                      const SingleActivator(LogicalKeyboardKey.escape):
                          _clearFilter,
                  },
                  child: TextField(
                    key: const ValueKey('table_quick_filter_input'),
                    controller: _filterController,
                    focusNode: _filterFocus,
                    style: UiType.textStyle(13, color: c.textStrong),
                    cursorColor: c.accent,
                    decoration: InputDecoration.collapsed(
                      hintText: 'Filter rows…',
                      hintStyle: UiType.textStyle(13, color: c.textSubtle),
                    ),
                    onChanged: _updateFilter,
                  ),
                ),
              ),
              if (hasText)
                GestureDetector(
                  key: const ValueKey('table_quick_filter_clear'),
                  behavior: HitTestBehavior.opaque,
                  onTap: _clearFilter,
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: Padding(
                      padding: const EdgeInsets.all(4),
                      child: Icon(LucideIcons.x, size: 14, color: c.textMuted),
                    ),
                  ),
                ),
            ],
          ),
        ),
      ],
    );
  }

  void _rebuild(VoidCallback fn) => setState(fn);
}
