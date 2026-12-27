import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_cards.dart';

Color _parseHexColor(IcPalette palette, String? hex, Color fallback) {
  if (hex == null || hex.isEmpty) return fallback;
  final raw = hex.trim().toLowerCase();
  if (!raw.startsWith('#')) {
    return palette.resolveAccent(raw);
  }
  final clean = raw.replaceFirst('#', '');
  if (clean.length == 6) {
    final v = int.tryParse('FF$clean', radix: 16);
    if (v != null) return Color(v);
  } else if (clean.length == 8) {
    final v = int.tryParse(clean, radix: 16);
    if (v != null) return Color(v);
  }
  return fallback;
}

final class IcColoredTabStrip extends StatelessWidget {
  const IcColoredTabStrip({
    super.key,
    required this.tabs,
    required this.onSelect,
  });

  final List<ColoredTabUiModel> tabs;
  final ValueChanged<String> onSelect;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Wrap(
      spacing: t.space.p6,
      runSpacing: t.space.p6,
      children: [
        for (final tab in tabs)
          NakedButton(
            onPressed: () => onSelect(tab.id),
            builder: (_, _, _) {
              final dot = _parseHexColor(t.colors, tab.colorHex, t.colors.accent);
              return Container(
                padding: EdgeInsets.symmetric(
                  horizontal: t.space.p10,
                  vertical: t.space.p6,
                ),
                decoration: BoxDecoration(
                  color: tab.selected ? t.colors.surface : t.colors.recessed,
                  borderRadius: BorderRadius.circular(t.radii.button),
                  border: Border.all(
                    color: tab.selected ? dot : t.colors.border,
                  ),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  spacing: 6,
                  children: [
                    Container(
                      width: 8,
                      height: 8,
                      decoration: BoxDecoration(
                        color: dot,
                        shape: BoxShape.circle,
                      ),
                    ),
                    Text(tab.label, style: t.type.controlLabel),
                  ],
                ),
              );
            },
          ),
      ],
    );
  }
}

final class IcMediaGrid extends StatelessWidget {
  const IcMediaGrid({
    super.key,
    required this.items,
    this.columns = 3,
    this.onSelect,
  });

  final List<MediaGridItemUiModel> items;
  final int columns;
  final ValueChanged<MediaGridItemUiModel>? onSelect;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return IcGrid(
      columns: columns,
      gap: t.space.p10,
      children: [
        for (final item in items)
          NakedButton(
            onPressed: onSelect != null ? () => onSelect!(item) : null,
            builder: (_, _, _) => Container(
              padding: EdgeInsets.all(t.space.p10),
              decoration: BoxDecoration(
                color: t.colors.surface,
                borderRadius: BorderRadius.circular(t.radii.card),
                border: Border.all(color: t.colors.border),
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: t.space.p6,
                children: [
                  Container(
                    height: 76,
                    alignment: Alignment.center,
                    decoration: BoxDecoration(
                      color: t.colors.recessed,
                      borderRadius: BorderRadius.circular(t.radii.button),
                    ),
                    child: item.thumbnailUri.startsWith('assets/')
                        ? Image.asset(
                            item.thumbnailUri,
                            fit: BoxFit.cover,
                            errorBuilder: (_, _, _) =>
                                const IcIcon(name: 'image', size: 22),
                          )
                        : const IcIcon(name: 'image', size: 22),
                  ),
                  Text(
                    item.title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.controlLabel,
                  ),
                  if (item.subtitle != null && item.subtitle!.isNotEmpty)
                    Text(
                      item.subtitle!,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.caption,
                    ),
                ],
              ),
            ),
          ),
      ],
    );
  }
}

final class IcCallDock extends StatelessWidget {
  const IcCallDock({super.key, required this.actions, this.onAction});

  final List<CallDockActionUiModel> actions;
  final ValueChanged<CallDockActionUiModel>? onAction;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p12,
        vertical: t.space.p8,
      ),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: t.colors.borderStrong),
      ),
      child: Wrap(
        spacing: t.space.p8,
        runSpacing: t.space.p6,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          for (final a in actions)
            IcButton(
              semanticsId: a.key,
              label: a.label ?? a.tooltip,
              icon: a.icon,
              tone: switch (a.tone.toLowerCase()) {
                'danger' => IcButtonTone.dangerPrimary,
                'accent' => IcButtonTone.primary,
                _ => IcButtonTone.secondary,
              },
              onPressed: onAction != null ? () => onAction!(a) : null,
            ),
        ],
      ),
    );
  }
}

final class IcGraphCanvas extends StatelessWidget {
  const IcGraphCanvas({
    super.key,
    required this.queryText,
    required this.nodes,
    required this.edges,
  });

  final String queryText;
  final List<GraphNodeItemUiModel> nodes;
  final List<GraphEdgeItemUiModel> edges;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          Text(queryText, style: t.type.codeSmall),
          Wrap(
            spacing: t.space.p8,
            runSpacing: t.space.p8,
            children: [
              for (final n in nodes)
                IcBadge(
                  label: n.label,
                  icon: 'brain',
                  tone: n.tone == 'accent'
                      ? IcStatusTone.accent
                      : IcStatusTone.neutral,
                ),
            ],
          ),
          if (edges.isNotEmpty)
            Text(
              '${nodes.length} nodes · ${edges.length} edges',
              style: t.type.caption,
            ),
        ],
      ),
    );
  }
}

final class IcFilterChipBar extends StatelessWidget {
  const IcFilterChipBar({
    super.key,
    required this.chips,
    required this.onToggle,
    this.onClearAll,
  });

  final List<FilterChipItemUiModel> chips;
  final ValueChanged<String> onToggle;
  final VoidCallback? onClearAll;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Wrap(
      spacing: t.space.p6,
      runSpacing: t.space.p6,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        for (final chip in chips)
          NakedButton(
            onPressed: () => onToggle(chip.id),
            builder: (_, state, _) => Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p10,
                vertical: 5,
              ),
              decoration: BoxDecoration(
                color: chip.selected ? t.colors.accentSoft : t.colors.recessed,
                borderRadius: BorderRadius.circular(t.radii.pill),
                border: Border.all(
                  color: chip.selected ? t.colors.accent : t.colors.border,
                ),
                boxShadow: state.isFocused ? t.focusRing : const [],
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                spacing: t.space.p4,
                children: [
                  if (chip.selected)
                    IcIcon(name: 'check', size: 12, color: t.colors.accent),
                  Text(
                    chip.count != null
                        ? '${chip.label} (${chip.count})'
                        : chip.label,
                    style: t.type.caption.copyWith(
                      color: chip.selected ? t.colors.accent : t.colors.ink,
                    ),
                  ),
                ],
              ),
            ),
          ),
        if (onClearAll != null)
          IcButton(
            label: 'Clear all',
            tone: IcButtonTone.link,
            size: IcControlSize.sm,
            onPressed: onClearAll,
          ),
      ],
    );
  }
}

final class IcTreeView extends StatelessWidget {
  const IcTreeView({
    super.key,
    required this.items,
    this.selectedId,
    this.onSelect,
  });

  final List<TreeItemUiModel> items;
  final String? selectedId;
  final ValueChanged<String>? onSelect;

  List<Widget> _buildNodes(
    IcThemeData t,
    List<TreeItemUiModel> list,
    int depth,
  ) {
    final out = <Widget>[];
    for (final item in list) {
      final isSel = item.id == selectedId;
      out.add(
        NakedButton(
          onPressed: onSelect != null ? () => onSelect!(item.id) : null,
          builder: (_, _, _) => Container(
            padding: EdgeInsets.fromLTRB(
              t.space.p8 + depth * 14.0,
              t.space.p6,
              t.space.p8,
              t.space.p6,
            ),
            decoration: BoxDecoration(
              color: isSel ? t.colors.surface : const Color(0x00000000),
              borderRadius: BorderRadius.circular(t.radii.button),
            ),
            child: Row(
              spacing: t.space.p6,
              children: [
                if (item.brandAsset != null && item.brandAsset!.isNotEmpty)
                  IcBrandIcon(assetId: item.brandAsset!, size: 16)
                else
                  IcIcon(
                    name: item.icon ?? 'folder',
                    size: 14,
                    color: isSel ? t.colors.accent : t.colors.inkMuted,
                  ),
                Expanded(child: Text(item.label, style: t.type.controlLabel)),
                if (item.badge != null && item.badge!.isNotEmpty)
                  IcBadge(label: item.badge!),
              ],
            ),
          ),
        ),
      );
      if (item.expanded && item.children.isNotEmpty) {
        out.addAll(_buildNodes(t, item.children, depth + 1));
      }
    }
    return out;
  }

  @override
  Widget build(BuildContext context) {
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: _buildNodes(IcTheme.of(context), items, 0),
    );
  }
}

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
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p6,
        children: [
          if (title != null && title!.isNotEmpty)
            Text(title!, style: t.type.h3),
          for (final row in entries)
            Row(
              spacing: t.space.p8,
              children: [
                SizedBox(
                  width: 112,
                  child: Text(row.label, style: t.type.caption),
                ),
                Expanded(child: Text(row.value, style: t.type.controlLabel)),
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
