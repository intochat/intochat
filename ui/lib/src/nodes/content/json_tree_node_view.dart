import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

final class _JsonRowData {
  const _JsonRowData({
    required this.path,
    required this.name,
    required this.depth,
    required this.value,
    this.parent,
  });

  final String path, name;
  final int depth;
  final Object? value;
  final String? parent;

  bool get isContainer => value is Map || value is List;

  String get display => switch (value) {
    final Map<String, dynamic> map => '{${map.length}}',
    final List<dynamic> list => '[${list.length}]',
    final String text => '"$text"',
    null => 'null',
    final other => '$other',
  };
}

List<_JsonRowData> _flattenJson(Object? root) {
  final rows = <_JsonRowData>[];
  void visit(Object? value, String? parent, int depth) {
    void add(String name, String path, Object? child) {
      rows.add(
        _JsonRowData(
          path: path,
          name: name,
          depth: depth,
          value: child,
          parent: parent,
        ),
      );
      visit(child, path, depth + 1);
    }

    if (value is Map<String, dynamic>) {
      for (final MapEntry(:key, value: child) in value.entries) {
        add(key, parent == null ? key : '$parent.$key', child);
      }
    } else if (value is List<dynamic>) {
      for (var i = 0; i < value.length; i++) {
        add('[$i]', '${parent ?? ''}[$i]', value[i]);
      }
    }
  }

  if (root is Map || root is List) {
    visit(root, null, 0);
  } else {
    rows.add(_JsonRowData(path: r'$', name: r'$', depth: 0, value: root));
  }
  return rows;
}

class JsonTreeNodeView extends StatefulWidget {
  const JsonTreeNodeView({super.key, required this.title, required this.json});

  final String title;
  final String json;

  @override
  State<JsonTreeNodeView> createState() => _JsonTreeNodeViewState();
}

class _JsonTreeNodeViewState extends State<JsonTreeNodeView> {
  final _filter = TextEditingController();
  final _expanded = <String>{};
  List<_JsonRowData>? _allRows;
  Map<String, _JsonRowData> _byPath = const {};
  List<_JsonRowData> _visible = const [];

  @override
  void initState() {
    super.initState();
    _parse(widget.json);
  }

  @override
  void didUpdateWidget(covariant JsonTreeNodeView oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.json != widget.json) _parse(widget.json);
  }

  @override
  void dispose() {
    _filter.dispose();
    super.dispose();
  }

  void _parse(String json) {
    try {
      _allRows = _flattenJson(jsonDecode(json));
      _byPath = {for (final r in _allRows!) r.path: r};
    } on FormatException {
      _allRows = null;
      _byPath = const {};
    }
    _recomputeVisible();
  }

  void _recomputeVisible() {
    final rows = _allRows;
    if (rows == null) {
      _visible = const [];
      return;
    }
    final query = _filter.text.trim().toLowerCase();
    bool isOpen(_JsonRowData row) {
      for (var p = row.parent; p != null; p = _byPath[p]?.parent) {
        if (!_expanded.contains(p)) return false;
      }
      return true;
    }

    bool matches(_JsonRowData row) =>
        row.name.toLowerCase().contains(query) ||
        row.path.toLowerCase().contains(query) ||
        (!row.isContainer && row.display.toLowerCase().contains(query));

    _visible = [
      for (final row in rows)
        if (query.isEmpty ? isOpen(row) : matches(row)) row,
    ];
  }

  void _toggle(String path) => setState(() {
    if (!_expanded.remove(path)) _expanded.add(path);
    _recomputeVisible();
  });

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final query = _filter.text.trim();

    final Widget body;
    if (_allRows == null) {
      body = Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        spacing: 6,
        children: [
          Text('Not valid JSON', style: UiType.textStyle(12, color: c.muted)),
          SelectableText(
            widget.json,
            style: UiType.tabularStyle(11.5, color: c.textBody),
          ),
        ],
      );
    } else if (_visible.isEmpty) {
      body = Padding(
        padding: const EdgeInsets.symmetric(vertical: 16),
        child: Text(
          'No matching properties.',
          textAlign: TextAlign.center,
          style: UiType.textStyle(12, color: c.muted),
        ),
      );
    } else {
      final listHeight = (_visible.length * 28.0).clamp(28.0, 360.0);
      body = SizedBox(
        height: listHeight,
        child: ListView.builder(
          primary: false,
          itemCount: _visible.length,
          itemExtent: 28.0,
          itemBuilder: (_, index) {
            final row = _visible[index];
            return _JsonRow(
              row: row,
              indent: query.isEmpty ? row.depth * 14.0 : 0,
              expanded: _expanded.contains(row.path),
              onToggle: row.isContainer ? () => _toggle(row.path) : null,
            );
          },
        ),
      );
    }

    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.surfaceRadius),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        spacing: 8,
        children: [
          Row(
            children: [
              Icon(LucideIcons.braces, size: 15, color: c.accent),
              const SizedBox(width: 6),
              Expanded(
                child: Text(
                  widget.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
            ],
          ),
          if (_allRows != null)
            SizedBox(
              height: 32,
              child: TextField(
                key: const ValueKey('json:filter'),
                controller: _filter,
                onChanged: (_) => setState(_recomputeVisible),
                style: UiType.textStyle(12, color: c.textStrong),
                decoration: InputDecoration(
                  isDense: true,
                  hintText: 'Filter properties…',
                  prefixIcon: Icon(
                    LucideIcons.search,
                    size: 14,
                    color: c.muted,
                  ),
                  contentPadding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 6,
                  ),
                ),
              ),
            ),
          body,
        ],
      ),
    );
  }
}

class _JsonRow extends StatelessWidget {
  const _JsonRow({
    required this.row,
    required this.indent,
    required this.expanded,
    required this.onToggle,
  });

  final _JsonRowData row;
  final double indent;
  final bool expanded;
  final VoidCallback? onToggle;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final valueColor = switch (row.value) {
      num() => c.working,
      bool() => c.accent,
      String() => c.done,
      null => c.subtle,
      _ => c.muted,
    };
    final content = Padding(
      padding: EdgeInsets.only(left: 6 + indent, right: 6),
      child: Row(
        children: [
          if (row.isContainer)
            Icon(
              expanded ? LucideIcons.chevronDown : LucideIcons.chevronRight,
              size: 14,
              color: c.muted,
            )
          else
            const SizedBox(width: 14),
          const SizedBox(width: 6),
          Text(
            row.name,
            style: UiType.tabularStyle(
              11.5,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              row.display,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              textAlign: TextAlign.right,
              style: UiType.tabularStyle(11.5, color: valueColor),
            ),
          ),
        ],
      ),
    );
    return Semantics(
      identifier: 'json-row:${row.path}',
      expanded: row.isContainer ? expanded : null,
      child: onToggle == null
          ? content
          : InkWell(
              key: ValueKey('json:${row.path}'),
              borderRadius: BorderRadius.circular(4),
              onTap: onToggle,
              child: content,
            ),
    );
  }
}
