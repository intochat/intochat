import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../core/node_renderer.dart';
import '../node_context.dart';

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
