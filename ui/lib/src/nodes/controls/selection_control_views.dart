import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'package:intochat_os_flutter_shell/src/primitives/app_icon/ic_app_icon.dart';
import '../../generated/node_commands.dart';
import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/mix/ui_theme.dart';
import '../node_context.dart';

Widget renderTabStripView(TabStripViewNode node, NodeContext ctx) {
  final props = TabStripProps.fromJson(ctx.childProps);
  final selectedId = props.selectedId ?? node.selectedId;
  final enabled = props.isEnabled && ctx.interactive;
  final index = props.items.indexWhere((item) => item.id == selectedId);
  return Semantics(
    label: controlNameOf(props.automationName, '', node.key),
    enabled: enabled,
    child: UiMixTabs(
      labels: [for (final item in props.items) item.label],
      icons: [
        for (final item in props.items)
          item.icon != null && item.icon!.isNotEmpty
              ? uiIcon(item.icon!)
              : null,
      ],
      badges: [for (final item in props.items) item.badge],
      index: index,
      disabled: enabled
          ? const {}
          : {for (var i = 0; i < props.items.length; i++) i},
      onChanged: (i) {
        if (enabled && i != index) {
          actTabStripSelect(ctx, '.', id: props.items[i].id);
        }
      },
    ),
  );
}

Widget renderComboBoxView(ComboBoxViewNode node, NodeContext ctx) {
  final props = ComboBoxProps.fromJson(ctx.childProps);
  final selectedId = props.selectedId ?? node.selectedId;
  final enabled = props.isEnabled && ctx.interactive;
  final selected = props.options.any((option) => option.id == selectedId)
      ? selectedId
      : null;
  return Semantics(
    label: controlNameOf(props.automationName, props.header, node.key),
    enabled: enabled,
    child: UiMixSelect<String>(
      label: props.header.isEmpty ? null : props.header,
      value: selected,
      items: [
        for (final option in props.options)
          UiMixSelectItem(option.id, option.label, detail: option.subtitle),
      ],
      onChanged: enabled
          ? (id) {
              if (id != selected) actComboBoxSelect(ctx, '.', id: id);
            }
          : null,
    ),
  );
}

Widget renderListBoxView(ListBoxViewNode node, NodeContext ctx) {
  final props = ListBoxProps.fromJson(ctx.childProps);
  final selectedId = props.selectedId ?? node.selectedId;
  final selectable =
      props.isEnabled &&
      ctx.interactive &&
      props.selectionMode == ListSelectionMode.single;
  return Semantics(
    label: controlNameOf(props.automationName, '', node.key),
    enabled: props.isEnabled,
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: MainAxisSize.min,
      spacing: 2,
      children: [
        for (final (index, item) in props.items.indexed) ...[
          if (item.group != null &&
              item.group!.trim().isNotEmpty &&
              (index == 0 || props.items[index - 1].group != item.group))
            Padding(
              key: ValueKey('${node.key}/group:$index:${item.group}'),
              padding: EdgeInsets.fromLTRB(10, index == 0 ? 4 : 12, 10, 4),
              child: Builder(
                builder: (context) {
                  final c = UiColors.of(context);
                  return Text(
                    item.group!,
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w700,
                      color: c.muted,
                      letterSpacing: 0.3,
                    ),
                  );
                },
              ),
            ),
          UiListItem(
            key: ValueKey('${node.key}/${item.id}'),
            semanticsId: 'item:${item.id}',
            title: item.title,
            subtitle: item.subtitle,
            icon: item.icon,
            leading: IcAppIcon.maybeLeadingForListItem(
              rawIcon: item.icon,
              showAppIcon: props.showAppIcons,
              hasSubtitle:
                  item.subtitle != null && item.subtitle!.trim().isNotEmpty,
            ),
            showAppIcon: props.showAppIcons,
            badge: item.badge,
            badgeTone: item.badgeTone,
            enabled: props.isEnabled,
            selected:
                props.selectionMode == ListSelectionMode.single &&
                item.id == selectedId,
            onTap: selectable && item.id != selectedId
                ? () => actListBoxSelect(ctx, '.', id: item.id)
                : null,
          ),
        ],
      ],
    ),
  );
}
