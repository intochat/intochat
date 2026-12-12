import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../design/patterns/patterns.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_shadows.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import 'action_nodes.dart';
import 'node_context.dart';
import 'node_renderer.dart';
import '../theme/ui_icon.dart';

// The designed patterns as nodes: a screen in C# picks the pattern and the
// kit draws it, so every page gets the same rows, labels and spacing.

/// A settings or app page: back link, page title, line, meta, then sections.
/// Always owns its own scroll view and reading-width cap (860px, matching design/apps/os)
/// so tall settings sections never trigger a RenderFlex bottom overflow.
Widget renderSettingsPage(SettingsPageNode node, NodeContext ctx) {
  final inner = ctx.deeper();
  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: node.automationName,
    child: LayoutBuilder(
      builder: (context, constraints) {
        final side = constraints.maxWidth > 1000 ? 56.0 : 32.0;
        final content = Align(
          alignment: Alignment.topLeft,
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 860),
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
                  _withFirst(
                    NodeRenderer.render(node.sections[i], inner),
                    i == 0,
                  ),
              ],
            ),
          ),
        );
        if (!constraints.hasBoundedHeight) {
          return Padding(
            padding: EdgeInsets.fromLTRB(side, 36, side, 56),
            child: content,
          );
        }
        return SingleChildScrollView(
          key: ValueKey('settings-page:${node.key}'),
          padding: EdgeInsets.fromLTRB(side, 36, side, 56),
          child: content,
        );
      },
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
  return LayoutBuilder(
    builder: (context, constraints) {
      final c = UiColors.of(context);
      final crossAxis = constraints.hasBoundedWidth
          ? CrossAxisAlignment.stretch
          : CrossAxisAlignment.start;
      final rows = [
        for (var i = 0; i < node.children.length; i++)
          _FirstRow(
            first: i == 0,
            child: NodeRenderer.render(node.children[i], inner),
          ),
      ];
      final section = Column(
        crossAxisAlignment: crossAxis,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (node.label.trim().isNotEmpty)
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
                boxShadow: UiShadows.xs(c),
              ),
              child: DecoratedBox(
                decoration: BoxDecoration(
                  borderRadius: BorderRadius.circular(UiRadius.card),
                  gradient: LinearGradient(
                    begin: Alignment.topCenter,
                    end: Alignment.bottomCenter,
                    stops: const [0.0, 0.08],
                    colors: [
                      c.isDark
                          ? const Color(0x0FFFFFFF)
                          : const Color(0x99FFFFFF),
                      const Color(0x00FFFFFF),
                    ],
                  ),
                ),
                child: Column(
                  crossAxisAlignment: crossAxis,
                  mainAxisSize: MainAxisSize.min,
                  children: rows,
                ),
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
          // The tag is a word about the setting, so it sits right after the label; the control keeps the trailing edge.
          labelTrailing: tag == null || tag.isEmpty ? null : UiTag(tag),
          control: node.control == null
              ? null
              : NodeRenderer.render(node.control!, inner),
          below: node.below == null
              ? null
              : NodeRenderer.render(node.below!, inner),
        ),
      );
    },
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

/// Canonical WinUI 3 `ListDetailsView` master-detail window template (`masterDetail`).
Widget renderMasterDetail(MasterDetailNode node, NodeContext ctx) {
  final inner = ctx.deeper();
  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: node.automationName,
    child: LayoutBuilder(
      builder: (context, constraints) {
        final c = UiColors.of(context);
        final type = UiType.of(context);
        final tokens = UiTokens.of(context);
        final boundedHeight =
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
        final compact =
            constraints.hasBoundedWidth && constraints.maxWidth < 720;

        final headerTitleBlock = Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            Text(
              node.title,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: type.title.copyWith(
                fontSize: 20,
                fontWeight: FontWeight.w700,
                color: c.strong,
              ),
            ),
            if (node.subtitle != null && node.subtitle!.trim().isNotEmpty) ...[
              const SizedBox(height: 2),
              Text(
                node.subtitle!.trim(),
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: type.meta.copyWith(fontSize: 12.5, color: c.muted),
              ),
            ],
          ],
        );

        final header = Padding(
          padding: const EdgeInsets.fromLTRB(20, 14, 20, 12),
          child: compact && node.headerActions != null
              ? Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    headerTitleBlock,
                    const SizedBox(height: 10),
                    SingleChildScrollView(
                      primary: false,
                      scrollDirection: Axis.horizontal,
                      child: NodeRenderer.render(node.headerActions!, inner),
                    ),
                  ],
                )
              : Row(
                  children: [
                    Expanded(child: headerTitleBlock),
                    if (node.headerActions != null) ...[
                      const SizedBox(width: 12),
                      Flexible(
                        child: SingleChildScrollView(
                          primary: false,
                          scrollDirection: Axis.horizontal,
                          child: NodeRenderer.render(
                            node.headerActions!,
                            inner,
                          ),
                        ),
                      ),
                    ],
                  ],
                ),
        );

        final bannerWidget = node.banner == null
            ? null
            : Padding(
                padding: const EdgeInsets.fromLTRB(20, 0, 20, 10),
                child: NodeRenderer.render(node.banner!, inner),
              );

        final masterContent = Padding(
          padding: const EdgeInsets.fromLTRB(14, 12, 14, 16),
          child: NodeRenderer.render(node.master, inner),
        );

        final detailFills = NodeRenderer.fills(node.detail);
        final rawDetail = NodeRenderer.render(node.detail, inner);
        final detailContent = detailFills
            ? Padding(padding: const EdgeInsets.all(20), child: rawDetail)
            : SingleChildScrollView(
                primary: false,
                padding: const EdgeInsets.fromLTRB(24, 20, 24, 32),
                child: Align(
                  alignment: Alignment.topLeft,
                  child: ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 880),
                    child: rawDetail,
                  ),
                ),
              );

        if (compact) {
          final stacked = Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: MainAxisSize.min,
            children: [
              header,
              ?bannerWidget,
              Container(height: 1, color: c.hairline),
              masterContent,
              Container(height: 1, color: c.hairline),
              Padding(padding: const EdgeInsets.all(16), child: rawDetail),
            ],
          );
          return boundedHeight
              ? SingleChildScrollView(primary: false, child: stacked)
              : stacked;
        }

        final clampedMasterWidth = node.masterWidth.clamp(260.0, 460.0);
        final bodyRow = Row(
          crossAxisAlignment: boundedHeight
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          children: [
            Container(
              width: clampedMasterWidth,
              decoration: BoxDecoration(
                color: c.recessed.withValues(alpha: 0.55),
                border: Border(right: BorderSide(color: c.hairline, width: 1)),
              ),
              child: boundedHeight
                  ? SingleChildScrollView(primary: false, child: masterContent)
                  : masterContent,
            ),
            Expanded(
              child: AnimatedSwitcher(
                duration: tokens.fast,
                switchInCurve: tokens.ease,
                child: KeyedSubtree(
                  key: ValueKey(
                    'master-detail-stage:${NodeRenderer.keyOf(node.detail) ?? node.detail.kind}',
                  ),
                  child: boundedHeight
                      ? detailContent
                      : Padding(
                          padding: const EdgeInsets.all(20),
                          child: rawDetail,
                        ),
                ),
              ),
            ),
          ],
        );

        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
          children: [
            header,
            ?bannerWidget,
            Container(height: 1, color: c.hairline),
            if (boundedHeight) Expanded(child: bodyRow) else bodyRow,
          ],
        );
      },
    ),
  );
}

/// Canonical studio/IDE workbench page template (`workbenchPage`) with
/// deterministic `Expanded` stage geometry (eliminating dead flex voids).
Widget renderWorkbenchPage(WorkbenchPageNode node, NodeContext ctx) {
  final inner = ctx.deeper();
  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: node.automationName,
    child: LayoutBuilder(
      builder: (context, constraints) {
        final c = UiColors.of(context);
        final type = UiType.of(context);
        final boundedHeight =
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
        final hasHeader =
            node.title.trim().isNotEmpty ||
            (node.subtitle?.trim().isNotEmpty ?? false) ||
            node.headerActions != null;

        final stagePadding = node.padStage
            ? const EdgeInsets.fromLTRB(20, 12, 20, 16)
            : EdgeInsets.zero;

        final stageFills = NodeRenderer.fills(node.stage);
        final renderedStage = NodeRenderer.render(node.stage, inner);
        final Widget stageArea = boundedHeight
            ? Padding(
                padding: stagePadding,
                child: stageFills
                    ? renderedStage
                    : SingleChildScrollView(
                        primary: false,
                        child: renderedStage,
                      ),
              )
            : Padding(padding: stagePadding, child: renderedStage);

        final compactHeader =
            constraints.hasBoundedWidth && constraints.maxWidth < 640;
        final titleColumn = Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            if (node.title.trim().isNotEmpty)
              Text(
                node.title,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: type.title.copyWith(
                  fontSize: 15,
                  fontWeight: FontWeight.w700,
                  color: c.strong,
                ),
              ),
            if (node.subtitle != null && node.subtitle!.trim().isNotEmpty) ...[
              const SizedBox(height: 2),
              Text(
                node.subtitle!.trim(),
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: type.meta.copyWith(fontSize: 12, color: c.muted),
              ),
            ],
          ],
        );

        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
          children: [
            if (hasHeader)
              Padding(
                padding: const EdgeInsets.fromLTRB(20, 14, 20, 10),
                child: compactHeader && node.headerActions != null
                    ? Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          titleColumn,
                          const SizedBox(height: 10),
                          SingleChildScrollView(
                            primary: false,
                            scrollDirection: Axis.horizontal,
                            child: NodeRenderer.render(
                              node.headerActions!,
                              inner,
                            ),
                          ),
                        ],
                      )
                    : Row(
                        children: [
                          Expanded(child: titleColumn),
                          if (node.headerActions != null) ...[
                            const SizedBox(width: 12),
                            Flexible(
                              child: SingleChildScrollView(
                                primary: false,
                                scrollDirection: Axis.horizontal,
                                child: NodeRenderer.render(
                                  node.headerActions!,
                                  inner,
                                ),
                              ),
                            ),
                          ],
                        ],
                      ),
              ),
            if (node.banner != null)
              Padding(
                padding: const EdgeInsets.fromLTRB(20, 0, 20, 10),
                child: NodeRenderer.render(node.banner!, inner),
              ),
            if (node.toolbar != null) ...[
              Padding(
                padding: const EdgeInsets.fromLTRB(20, 0, 20, 10),
                child: NodeRenderer.render(node.toolbar!, inner),
              ),
              Container(height: 1, color: c.hairline),
            ] else if (hasHeader)
              Container(height: 1, color: c.hairline),
            if (boundedHeight) Expanded(child: stageArea) else stageArea,
          ],
        );
      },
    ),
  );
}
