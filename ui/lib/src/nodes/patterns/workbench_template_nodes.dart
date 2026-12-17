import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../core/node_renderer.dart';
import '../node_context.dart';

/// Canonical WinUI 3 `ListDetailsView` master-detail window template (`masterDetail`).
Widget renderMasterDetail(MasterDetailNode node, NodeContext ctx) {
  final inner = ctx.deeper();
  return UiMasterDetail(
    title: node.title,
    subtitle: node.subtitle,
    masterWidth: node.masterWidth,
    automationName: node.automationName,
    headerActions: node.headerActions == null
        ? null
        : NodeRenderer.render(node.headerActions!, inner),
    banner: node.banner == null
        ? null
        : NodeRenderer.render(node.banner!, inner),
    master: NodeRenderer.render(node.master, inner),
    detail: NodeRenderer.render(node.detail, inner),
    detailFills: NodeRenderer.fills(node.detail),
    detailKey:
        'master-detail-stage:${NodeRenderer.keyOf(node.detail) ?? node.detail.kind}',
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
                          Align(
                            alignment: AlignmentDirectional.centerStart,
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
                            ConstrainedBox(
                              constraints: BoxConstraints(
                                maxWidth: constraints.hasBoundedWidth
                                    ? math.max(
                                        160.0,
                                        (constraints.maxWidth - 40.0) * 0.6,
                                      )
                                    : double.infinity,
                              ),
                              child: NodeRenderer.render(
                                node.headerActions!,
                                inner,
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
