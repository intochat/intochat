import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../wire/wire.dart';
import '../actions/button_nodes.dart';
import '../node_context.dart';

Widget renderToast(ToastNode node, NodeContext ctx) =>
    KitToastBody(message: node.message);

// --- src/nodes/info_bar.dart ---
Widget renderInfoBar(InfoBarNode node, NodeContext ctx) => Builder(
  builder: (context) => Semantics(
    label: node.automationName.isEmpty ? null : node.automationName,
    container: true,
    child: UiInfoBar(
      severity: switch (nodeToneOf(node.tone)) {
        UiNodeTone.done => 'success',
        UiNodeTone.working => 'warning',
        UiNodeTone.error => 'error',
        UiNodeTone.accent || UiNodeTone.neutral => 'info',
      },
      title: node.title,
      body: node.message,
      trailing: node.action == null ? null : renderButton(node.action!, ctx),
      onDismiss: node.close == null || !ctx.interactive
          ? null
          : () => pressCommand(node.key, node.close, ctx, context),
    ),
  ),
);

// --- src/nodes/progress.dart ---
Widget renderProgress(ProgressNode node, NodeContext ctx) => Builder(
  builder: (context) {
    final c = UiColors.of(context);
    final determinate =
        !node.isIndeterminate && !node.value.isNaN && node.value >= 0;
    final normalized = determinate
        ? (node.value > 1 ? node.value / 100 : node.value).clamp(0.0, 1.0)
        : 0.0;
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        UiProgress(
          determinate: determinate,
          value: normalized,
          label: node.label,
          error: node.showError,
          ring: node.ring,
        ),
        if (node.detail case final detail? when detail.isNotEmpty) ...[
          const SizedBox(height: 4),
          Text(
            detail,
            style: UiType.tabularStyle(
              12.5,
              color: node.showError ? c.error : c.muted,
            ),
          ),
        ],
      ],
    );
  },
);

