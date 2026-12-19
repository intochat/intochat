import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../primitives/primitives.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/mix/ui_theme.dart';
import '../../wire/wire.dart';
import '../core/node_renderer.dart';
import '../core/wire_widget_mappers.dart';
import '../node_context.dart';

const _guardArgKeys = ['guardReason', 'tooltip'];

bool _hasValidCommand(Command? command) =>
    command != null &&
    command.target.trim().isNotEmpty &&
    command.signal.trim().isNotEmpty;

String? _resolveButtonHint(ButtonNode node) {
  final tooltip = node.tooltip;
  if (tooltip != null && tooltip.trim().isNotEmpty) {
    return tooltip.trim();
  }
  final args = node.command?.args;
  if (args is Map) {
    for (final k in _guardArgKeys) {
      final v = args[k];
      if (v is String && v.trim().isNotEmpty) {
        return v.trim();
      }
    }
  }
  return null;
}

Widget renderButton(
  ButtonNode node,
  NodeContext ctx, {
  bool allowEllipsis = true,
}) => !node.visible
    ? const SizedBox.shrink()
    : Builder(
        builder: (context) {
          final hasValidCommand = _hasValidCommand(node.command);
          final interactive =
              node.enabled &&
              ctx.interactive &&
              (hasValidCommand || node.intent != null);
          final onPressed = interactive
              ? () => pressCommand(
                  node.key,
                  node.command,
                  ctx,
                  context,
                  intent: node.intent,
                )
              : null;
          final tooltip = _resolveButtonHint(node);
          final rawStyle = node.style;
          final structuredStyle = rawStyle is Map
              ? UiStyleData.fromWire(rawStyle)
              : null;
          final preset = node.variant != null
              ? parseButtonVariant(node.variant!)
              : parseButtonStyle(rawStyle is String ? rawStyle : '', node.tone);
          final resolvedSize = node.size != null
              ? mapControlSize(node.size!)
              : null;
          final leadingSlot = node.leading != null
              ? NodeRenderer.render(node.leading!, ctx.deeper())
              : null;
          final trailingSlot = node.trailing != null
              ? NodeRenderer.render(node.trailing!, ctx.deeper())
              : null;

          return UiMixButton(
            key: ValueKey('button:${node.key}'),
            label: node.label,
            icon: node.icon,
            compact: node.small,
            size: resolvedSize,
            loading: node.loading,
            leading: leadingSlot,
            trailing: trailingSlot,
            tooltip: tooltip,
            style: structuredStyle,
            preset: preset,
            enabled: interactive,
            semanticsLabel: node.automationName.isEmpty
                ? node.key
                : node.automationName,
            allowEllipsis: allowEllipsis,
            onPressed: onPressed,
          );
        },
      );

Future<ActivationOutcome> pressCommand(
  String key,
  Command? command,
  NodeContext ctx,
  BuildContext? context, {
  String? value,
  IntentNode? intent,
}) async {
  if (!_hasValidCommand(command)) {
    if (intent == null || !ctx.interactive) return ActivationOutcome.refused;
    final performed = await ctx.perform(
      intent,
      context: context != null && context.mounted ? context : null,
    );
    return performed ? ActivationOutcome.accepted : ActivationOutcome.refused;
  }
  final validCommand = command!;
  final densityChange = parseDensityChangeCommand(
    validCommand.signal,
    validCommand.args,
  );
  if (densityChange != null && context != null && context.mounted) {
    final controller = UiThemeSeedsController.maybeOf(context);
    if (controller != null) {
      controller.setSeeds(controller.seeds.copyWith(density: densityChange));
    }
  }
  return ctx.act(
    validCommand.target,
    validCommand.signal,
    validCommand.args ?? const <String, Object?>{},
    value: value,
    context: context,
  );
}

Widget renderIconButton(IconButtonNode node, NodeContext ctx) => !node.visible
    ? const SizedBox.shrink()
    : Builder(
        builder: (context) {
          final hasValidCommand = _hasValidCommand(node.command);
          final interactive =
              node.enabled &&
              ctx.interactive &&
              (hasValidCommand || node.intent != null);
          final onPressed = interactive
              ? () => pressCommand(
                  node.key,
                  node.command,
                  ctx,
                  context,
                  intent: node.intent,
                )
              : null;
          final iconData = uiIcon(node.icon) ?? Icons.circle_outlined;
          final structuredStyle = node.style is Map
              ? UiStyleData.fromWire(node.style)
              : null;
          final child = structuredStyle != null
              ? UiMixIconButton(
                  key: ValueKey('iconButton:${node.key}'),
                  icon: iconData,
                  tooltip: node.tooltip,
                  enabled: interactive,
                  style: structuredStyle,
                  onPressed: onPressed,
                )
              : UiGhostIconButton(
                  key: ValueKey('iconButton:${node.key}'),
                  icon: iconData,
                  label: node.tooltip,
                  onPressed: onPressed,
                );
          return Semantics(
            label: node.automationName.isEmpty ? node.key : node.automationName,
            button: true,
            child: child,
          );
        },
      );

Widget renderIntent(IntentNode node, NodeContext ctx) =>
    const SizedBox.shrink();
