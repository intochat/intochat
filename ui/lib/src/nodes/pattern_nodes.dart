import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../design/patterns/patterns.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import 'action_nodes.dart';
import 'node_context.dart';
import 'node_renderer.dart';
import '../theme/ui_icon.dart';
import '../theme/wire_node_values.dart';

// The designed patterns as nodes: a screen in C# picks the pattern and the
// kit draws it, so every page gets the same rows, labels and spacing.

/// A settings or app page: back link, page title, line, meta, then sections.
Widget renderSettingsPage(SettingsPageNode node, NodeContext ctx) {
  final inner = ctx.deeper();
  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: node.automationName,
    child: Builder(
      builder: (context) => Padding(
        padding: const EdgeInsets.fromLTRB(32, 28, 32, 40),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: MainAxisSize.min,
          children: [
            UiSectionHeader(
              title: node.title,
              line: node.line,
              danger: node.danger,
              backLabel: node.backLabel,
              onBack:
                  node.backLabel == null ||
                      node.back == null ||
                      !ctx.interactive
                  ? null
                  : () => pressCommand(
                      '${node.key}:back',
                      node.back,
                      ctx,
                      context,
                    ),
              meta: node.meta == null
                  ? null
                  : NodeRenderer.render(node.meta!, inner),
              trailing: node.trailing == null
                  ? null
                  : NodeRenderer.render(node.trailing!, inner),
            ),
            for (var i = 0; i < node.sections.length; i++)
              _withFirst(NodeRenderer.render(node.sections[i], inner), i == 0),
          ],
        ),
      ),
    ),
  );
}

Widget _withFirst(Widget child, bool first) =>
    _FirstSection(first: first, child: child);

/// Tells a section whether it is the first on its page (no gap above its label).
class _FirstSection extends InheritedWidget {
  const _FirstSection({required this.first, required super.child});

  final bool first;

  static bool of(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<_FirstSection>()?.first ??
      false;

  @override
  bool updateShouldNotify(_FirstSection oldWidget) => oldWidget.first != first;
}

/// A group label over one hairline panel of rows.
Widget renderSettingsSection(SettingsSectionNode node, NodeContext ctx) {
  final inner = ctx.deeper();
  return Builder(
    builder: (context) {
      final c = UiColors.of(context);
      final rows = [
        for (var i = 0; i < node.children.length; i++)
          _FirstRow(
            first: i == 0,
            child: NodeRenderer.render(node.children[i], inner),
          ),
      ];
      final section = Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          UiGroupLabel(
            node.label,
            first: _FirstSection.of(context),
            trailing: node.trailing == null
                ? null
                : NodeRenderer.render(node.trailing!, inner),
          ),
          if (node.flat)
            ...rows
          else
            DecoratedBox(
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(UiRadius.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                mainAxisSize: MainAxisSize.min,
                children: rows,
              ),
            ),
          if (node.description case final d? when d.trim().isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 8, left: 2),
              child: Text(d, style: UiType.textStyle(13, color: c.textMuted)),
            ),
        ],
      );
      return Semantics(
        container: true,
        explicitChildNodes: true,
        label: node.automationName,
        child: section,
      );
    },
  );
}

/// Tells a row whether it opens its panel (no hairline above).
class _FirstRow extends InheritedWidget {
  const _FirstRow({required this.first, required super.child});

  final bool first;

  static bool of(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<_FirstRow>()?.first ?? false;

  @override
  bool updateShouldNotify(_FirstRow oldWidget) => oldWidget.first != first;
}

/// One setting: label and help at the left, the control at the right.
Widget renderSettingRow(SettingRowNode node, NodeContext ctx) {
  final inner = ctx.deeper();
  return Builder(
    builder: (context) {
      final c = UiColors.of(context);
      // A row that names an icon keeps its place in the column even when the kit does not know the name.
      final icon = node.icon == null
          ? null
          : uiIcon(node.icon!) ?? LucideIcons.appWindow;
      final tag = node.tag?.trim();
      return Semantics(
        container: true,
        explicitChildNodes: true,
        label: node.automationName,
        child: UiSettingRow(
          label: node.label,
          help: node.help,
          first: _FirstRow.of(context),
          leading: icon == null
              ? null
              : Icon(icon, size: 16, color: c.textMuted),
          control: _rowControl(node, inner, tag),
          below: node.below == null
              ? null
              : NodeRenderer.render(node.below!, inner),
        ),
      );
    },
  );
}

Widget? _rowControl(SettingRowNode node, NodeContext ctx, String? tag) {
  final control = node.control == null
      ? null
      : NodeRenderer.render(node.control!, ctx);
  if (tag == null || tag.isEmpty) return control;
  return Row(
    mainAxisSize: MainAxisSize.min,
    children: [
      UiTag(tag),
      if (control != null) ...[const SizedBox(width: 12), control],
    ],
  );
}

/// One thread in a chat sidebar.
Widget renderThreadRow(ThreadRowNode node, NodeContext ctx) => Builder(
  builder: (context) {
    final c = UiColors.of(context);
    final VoidCallback? onTap = node.command == null || !ctx.interactive
        ? null
        : () => pressCommand(node.key, node.command, ctx, context);
    final row = UiSessionRow(
      title: node.title,
      icon: uiIcon(node.icon) ?? LucideIcons.messageSquare,
      preview: node.preview,
      active: node.active,
      unread: node.unread,
      working: node.working,
      trailing: node.pinned
          ? Icon(LucideIcons.pin, size: 13, color: c.textSubtle)
          : null,
      onTap: onTap,
    );
    return Semantics(
      container: true,
      button: node.command != null,
      selected: node.active,
      label: node.automationName,
      onTap: onTap,
      excludeSemantics: true,
      child: row,
    );
  },
);

/// A status as an icon and a word.
Widget renderStatusWord(StatusWordNode node, NodeContext ctx) =>
    UiStatusWord(kind: parseStatusWordKind(node.statusKind), label: node.label);
