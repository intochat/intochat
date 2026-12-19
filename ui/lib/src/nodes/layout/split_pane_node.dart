import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../primitives/surfaces/split_pane.dart';
import '../core/node_renderer.dart';
import '../node_context.dart';

const double kCompactSplitPaneBreakpoint = kCompactUiSplitPaneBreakpoint;

Widget renderSplitPane(SplitPaneNode node, NodeContext ctx) => UiSplitPane(
  leading: NodeRenderer.render(node.leading, ctx.deeper()),
  trailing: NodeRenderer.render(node.trailing, ctx.deeper()),
  leadingExtent: node.leadingExtent,
  gap: node.gap,
  trailingDrawer: node.trailingDrawer,
  collapseBreakpoint: node.collapseBreakpoint,
  trailingFraction: node.trailingFraction,
  sidebarCollapsible: node.sidebarCollapsible,
  minLeadingExtent: node.minLeadingExtent,
  maxLeadingExtent: node.maxLeadingExtent,
  extentStorageKey: node.extentStorageKey,
  leadingScrolls: !NodeRenderer.fills(node.leading),
  trailingScrolls: !NodeRenderer.fills(node.trailing),
  interactive: ctx.interactive,
);
