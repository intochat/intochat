import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../generated/node_commands.dart';
import '../../primitives/primitives.dart';
import '../../theme/mix/ui_theme.dart';
import '../../wire/wire.dart';
import '../core/node_common.dart';
import '../core/wire_widget_mappers.dart';
import '../node_context.dart';

// --- src/nodes/button_view.dart ---
Widget renderButtonView(ButtonViewNode node, NodeContext ctx) {
  final props = ButtonProps.fromJson(ctx.childProps);
  final enabled = props.isEnabled && ctx.interactive;
  final preset = props.variant != null
      ? parseButtonVariant(props.variant!)
      : parseButtonStyle('', props.tone ?? '');
  final resolvedSize = props.size != null ? mapControlSize(props.size!) : null;
  final shortcutText = props.shortcut?.trim() ?? '';
  return Builder(
    builder: (context) => Semantics(
      label: controlNameOf(props.automationName, props.label, node.key),
      button: true,
      enabled: enabled && !props.isLoading,
      child: ExcludeSemantics(
        child: UiMixButton(
          key: ValueKey('buttonControl:${node.key}'),
          label: props.label,
          icon: props.icon,
          compact: props.compact,
          size: resolvedSize,
          loading: props.isLoading,
          trailing: shortcutText.isNotEmpty
              ? UiKeyCap.flat(shortcutText)
              : null,
          tooltip: props.tooltip,
          preset: preset,
          enabled: enabled,
          onPressed: enabled && !props.isLoading
              ? () {
                  final onClick = props.onClick;
                  if (onClick != null) {
                    final nextDensity = parseDensityChangeCommand(
                      onClick.signal,
                      onClick.args,
                    );
                    if (nextDensity != null) {
                      final controller = UiThemeSeedsController.maybeOf(
                        context,
                      );
                      if (controller != null) {
                        controller.setSeeds(
                          controller.seeds.copyWith(density: nextDensity),
                        );
                      }
                    }
                  }
                  unawaited(actButtonClick(ctx, '.'));
                }
              : null,
        ),
      ),
    ),
  );
}

// --- src/nodes/check_box_view.dart ---
Widget renderCheckBoxView(CheckBoxViewNode node, NodeContext ctx) {
  final props = CheckBoxProps.fromJson(ctx.childProps);
  final enabled = props.isEnabled && ctx.interactive;
  // A controlled box draws the parent's value; otherwise the neuron's.
  final isOn = props.isOn ?? node.isOn;
  return Semantics(
    label: controlNameOf(props.automationName, props.label, node.key),
    checked: isOn,
    enabled: enabled,
    child: ExcludeSemantics(
      child: UiMixCheckbox(
        value: isOn,
        label: props.label,
        enabled: enabled,
        onChanged: enabled
            ? (_) => actCheckBoxSetChecked(ctx, '.', isOn: !isOn)
            : null,
      ),
    ),
  );
}

// --- src/nodes/toggle_switch_view.dart ---
Widget renderToggleSwitchView(ToggleSwitchViewNode node, NodeContext ctx) {
  final props = ToggleSwitchProps.fromJson(ctx.childProps);
  // A controlled switch draws the parent's value; otherwise the neuron's.
  final isOn = props.isOn ?? node.isOn;
  final content = isOn ? props.onContent : props.offContent;
  // Without a label (a setting row names it) the switch takes only its own width.
  final labelled = props.label.isNotEmpty;
  return Row(
    mainAxisSize: labelled ? MainAxisSize.max : MainAxisSize.min,
    children: [
      if (labelled) Expanded(child: Text(props.label)),
      if (content != null && content.isNotEmpty)
        Padding(padding: const EdgeInsets.only(right: 8), child: Text(content)),
      InFlightToggle(
        value: isOn,
        enabled: props.isEnabled && ctx.interactive,
        locked: props.locked,
        lockedReason: props.lockedReason,
        semanticLabel: controlNameOf(
          props.automationName,
          props.label,
          node.key,
        ),
        onChanged: (on) => actToggleSwitchSetChecked(ctx, '.', isOn: on),
      ),
    ],
  );
}

/// A switch that is disabled while its change is in flight. It always draws [value], the server's: a controlled switch's value comes
/// from its parent's props, so a refused change draws the value it had once the change settles.
class InFlightToggle extends StatefulWidget {
  const InFlightToggle({
    super.key,
    required this.value,
    required this.enabled,
    required this.semanticLabel,
    required this.onChanged,
    this.locked = false,
    this.lockedReason,
  });

  final bool value;
  final bool enabled;
  final bool locked;
  final String? lockedReason;
  final String semanticLabel;
  final Future<Object?> Function(bool on) onChanged;

  @override
  State<InFlightToggle> createState() => _InFlightToggleState();
}

class _InFlightToggleState extends State<InFlightToggle> {
  bool _inFlight = false;

  Future<void> _change(bool on) async {
    setState(() => _inFlight = true);
    try {
      await widget.onChanged(on);
    } finally {
      if (mounted) setState(() => _inFlight = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final enabled = widget.enabled && !widget.locked && !_inFlight;
    return UiMixToggle(
      value: widget.value,
      enabled: enabled,
      locked: widget.locked,
      lockedReason: widget.lockedReason,
      semanticLabel: widget.semanticLabel,
      onChanged: enabled ? _change : null,
    );
  }
}

// --- src/nodes/expander_view.dart ---
Widget renderExpanderView(ExpanderViewNode node, NodeContext ctx) {
  final props = ExpanderProps.fromJson(ctx.childProps);
  final enabled = props.isEnabled && ctx.interactive;
  return Semantics(
    label: controlNameOf(props.automationName, props.header, node.key),
    button: true,
    enabled: enabled,
    expanded: node.isExpanded,
    child: UiMixExpander(
      header: props.header,
      isExpanded: node.isExpanded,
      enabled: enabled,
      onExpandedChanged: (expanded) =>
          actExpanderExpand(ctx, '.', isExpanded: expanded),
      body: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: renderAll(props.children, ctx),
      ),
    ),
  );
}
