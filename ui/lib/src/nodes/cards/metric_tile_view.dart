import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'package:intochat_os_flutter_shell/src/primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/wire/wire.dart';
import '../actions/button_nodes.dart';
import '../core/node_common.dart';
import '../node_context.dart';

export 'package:intochat_os_flutter_shell/src/primitives/surfaces/metric_tile.dart' show SparklinePainter;

Widget renderMetricTile(MetricTileNode node, NodeContext ctx) =>
    MetricTileView(node: node, ctx: ctx);

class MetricTileView extends StatelessWidget {
  const MetricTileView({super.key, required this.node, required this.ctx});

  final MetricTileNode node;
  final NodeContext ctx;

  static TagTone _tagTone(String wireTone) => switch (nodeToneOf(wireTone)) {
    UiNodeTone.done => TagTone.done,
    UiNodeTone.working => TagTone.working,
    UiNodeTone.error => TagTone.error,
    UiNodeTone.accent => TagTone.accent,
    UiNodeTone.neutral => TagTone.neutral,
  };

  @override
  Widget build(BuildContext context) {
    final actions = node.actions ?? const <ButtonNode>[];
    return UiMetricTile(
      tileId: node.id,
      appId: node.appId,
      title: node.title,
      value: node.value,
      delta: node.delta,
      deltaTone: _tagTone(node.deltaTone),
      statusLabel: node.statusLabel,
      statusTone: _tagTone(node.statusTone),
      sparkline: node.sparkline,
      threshold: node.threshold,
      actions: [for (final btn in actions) renderButton(btn, ctx.deeper())],
    );
  }
}
