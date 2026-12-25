import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';
import '../node_context.dart';

Widget renderToggleNode(ToggleNode node, NodeContext ctx) {
  final enabled = node.isEnabled && ctx.interactive;
  return Semantics(
    label: node.label.isNotEmpty ? node.label : node.key,
    toggled: node.isOn,
    enabled: enabled,
    child: ExcludeSemantics(
      child: UiMixToggle(
        value: node.isOn,
        label: node.label,
        enabled: enabled,
        onChanged: enabled
            ? (next) => unawaited(
                ctx.act(
                  node.onToggle.target,
                  node.onToggle.signal,
                  node.onToggle.argsWithIsOn(next),
                ),
              )
            : null,
      ),
    ),
  );
}

Widget renderCheckBoxNode(CheckBoxNode node, NodeContext ctx) {
  final enabled = node.isEnabled && ctx.interactive;
  return Semantics(
    label: node.label.isNotEmpty ? node.label : node.key,
    checked: node.isOn,
    enabled: enabled,
    child: ExcludeSemantics(
      child: UiMixCheckbox(
        value: node.isOn,
        label: node.label,
        enabled: enabled,
        onChanged: enabled
            ? (next) => unawaited(
                ctx.act(
                  node.onToggle.target,
                  node.onToggle.signal,
                  node.onToggle.argsWithIsOn(next),
                ),
              )
            : null,
      ),
    ),
  );
}

Widget renderSliderNode(SliderNode node, NodeContext ctx) {
  final enabled = node.isEnabled && ctx.interactive;
  return Semantics(
    label: node.label.isNotEmpty ? node.label : node.key,
    enabled: enabled,
    child: UiMixSlider(
      value: node.value.clamp(node.min, node.max),
      min: node.min,
      max: node.max,
      enabled: enabled,
      onChanged: enabled
          ? (next) => unawaited(
              ctx.act(
                node.onChange.target,
                node.onChange.signal,
                node.onChange.argsWithValue(next),
              ),
            )
          : null,
    ),
  );
}

Widget renderSelectNode(SelectNode node, NodeContext ctx) {
  final enabled = node.isEnabled && ctx.interactive;
  final selected = node.options.any((o) => o.id == node.selectedId)
      ? node.selectedId
      : null;
  return Semantics(
    label: node.label.isNotEmpty ? node.label : node.key,
    enabled: enabled,
    child: UiMixSelect<String>(
      label: node.label.isEmpty ? null : node.label,
      value: selected,
      items: [
        for (final option in node.options)
          UiMixSelectItem(option.id, option.label, detail: option.subtitle),
      ],
      onChanged: enabled
          ? (id) {
              if (id != selected) {
                unawaited(
                  ctx.act(
                    node.onSelect.target,
                    node.onSelect.signal,
                    node.onSelect.argsWithId(id),
                    value: id,
                  ),
                );
              }
            }
          : null,
    ),
  );
}

Widget renderTabsNode(TabsNode node, NodeContext ctx) {
  final index = node.items.indexWhere((item) => item.id == node.selectedId);
  return Semantics(
    label: node.key,
    enabled: ctx.interactive,
    child: UiMixTabs(
      labels: [for (final item in node.items) item.label],
      icons: [
        for (final item in node.items)
          item.icon != null && item.icon!.isNotEmpty
              ? uiIcon(item.icon!)
              : null,
      ],
      badges: [for (final item in node.items) item.badge],
      index: index,
      onChanged: (i) {
        if (ctx.interactive && i != index && i >= 0 && i < node.items.length) {
          final id = node.items[i].id;
          unawaited(
            ctx.act(
              node.onSelect.target,
              node.onSelect.signal,
              node.onSelect.argsWithId(id),
              value: id,
            ),
          );
        }
      },
    ),
  );
}

Widget renderInlineWorkspaceNode(Node node, NodeContext ctx) {
  return Builder(
    builder: (context) {
      final c = UiColors.of(context);
      final summary = switch (node) {
        KanbanBoardNode(:final columns, :final cards) =>
          'Kanban (${columns.length} columns, ${cards.length} cards)',
        CodeDiffNode(:final files, :final comments) =>
          'Code Diff (${files.length} files, ${comments.length} comments)',
        DiagramCanvasNode(:final elements, :final edges, :final revision) =>
          'Diagram Canvas (rev $revision · ${elements.length} nodes, ${edges.length} edges)',
        PagedTableNode(:final columns, :final rows, :final total) =>
          'Table (${columns.length} cols, ${rows.length}/$total rows)',
        _ => node.kind,
      };
      return Container(
        padding: const EdgeInsets.all(12),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(UiTokens.of(context).card),
          border: Border.all(color: c.borderHairline),
        ),
        child: Text(summary, style: UiType.textStyle(13, color: c.textBody)),
      );
    },
  );
}
