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

/// A button sends its command through [pressCommand], or performs its
/// client-local intent. A refusal is shown by the host. When guarded
/// (`.Guard(rule)`) or carrying a tooltip, renders a `DESIGN.md` §10.8 [Tooltip].
///
/// Routes both legacy string presets (`"primary"`, `"secondary"`, `"ghost"`,
/// `"danger"`, `"link"`) and structured C# `Mix.Style()` JSON objects through
/// the single [UiMixButton] primitive.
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

/// Sends a control's [command] through [NodeContext.act] (`POST /act`), the
/// one route of a person's action, with the child-aware target and a field's
/// [value] beside the args (the server adds it as `value` and the screen
/// stamps who acted). A node with no command performs its client-local
/// [intent] itself; the server never sees it. [key] names the node for the
/// host's refusal message only.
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

// --- src/nodes/icon_button.dart ---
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

/// A bare intent is what a button performs; on its own it draws nothing.
Widget renderIntent(IntentNode node, NodeContext ctx) =>
    const SizedBox.shrink();
