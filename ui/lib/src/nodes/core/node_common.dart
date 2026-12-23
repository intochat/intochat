import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../actions/button_nodes.dart';
import '../node_context.dart';
import 'node_renderer.dart';

import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/nodes/cards/card_shell.dart';
import '../../theme/icons/brand_visuals.dart';
import '../../wire/wire.dart';

export '../../wire/wire.dart' show UiNodeTone, nodeToneOf;

UiTone toneOf(String tone) => switch (nodeToneOf(tone)) {
  UiNodeTone.done => UiTone.done,
  UiNodeTone.working => UiTone.working,
  UiNodeTone.error => UiTone.error,
  UiNodeTone.neutral || UiNodeTone.accent => UiTone.neutral,
};

CardSource cardSource(
  String name, {
  String? iconKey,
  String? capabilityLabel,
  bool approvalFallbackShield = false,
}) {
  final preferredLabel =
      (capabilityLabel != null && capabilityLabel.trim().isNotEmpty)
      ? capabilityLabel.trim()
      : null;
  final displayLabel =
      preferredLabel ?? (isDigitalBrainSourceName(name) ? '' : name.trim());
  final resolved = BrandVisuals.tryForIconKey(iconKey, label: displayLabel);
  if (resolved != null) {
    return CardSource(
      displayLabel.isEmpty ? resolved.label : displayLabel,
      IcBrandIcon(spec: resolved, size: 15),
    );
  }
  if (approvalFallbackShield) {
    final shield = BrandVisuals.fromNode(
      label: displayLabel,
      iconKey: 'capability:shield',
    );
    return CardSource(
      displayLabel.isEmpty ? 'Approval' : displayLabel,
      IcBrandIcon(spec: shield, size: 15),
    );
  }
  return CardSource(
    displayLabel.isEmpty ? name : displayLabel,
    const Icon(LucideIcons.box, size: 14),
  );
}

VoidCallback? pressOf(ButtonNode? button, NodeContext ctx) =>
    button == null || !button.enabled || !ctx.interactive
    ? null
    : () => pressCommand(
        button.key,
        button.command,
        ctx,
        null,
        intent: button.intent,
      );

Future<ActivationOutcome> sendPick(
  Command command,
  NodeContext ctx,
  String value,
) {
  final args = command.args;
  return ctx.act(
    command.target,
    command.signal,
    args is Map ? args.cast<String, Object?>() : const <String, Object?>{},
    value: value,
  );
}

List<Widget> renderAll(List<Node> nodes, NodeContext ctx) => [
  for (final node in nodes) NodeRenderer.render(node, ctx.deeper()),
];

Widget keyedControl(String? key, Widget child, {String? automationName}) {
  var wrapped = child;
  if (automationName != null && automationName.isNotEmpty) {
    wrapped = Semantics(label: automationName, container: true, child: wrapped);
  }
  return key == null || key.isEmpty
      ? wrapped
      : KeyedSubtree(
          key: ValueKey(key),
          child: Semantics(
            identifier: 'key:$key',
            container: true,
            explicitChildNodes: true,
            child: wrapped,
          ),
        );
}
