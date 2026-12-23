import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../wire/wire.dart';

export '../wire/wire.dart' show isApiKeyModelNote, resolveKeyedProviderId;

typedef ProviderKeySaver = Future<void> Function(
  String providerId,
  String apiKey,
);

class ModelPickerButton extends StatefulWidget {
  const ModelPickerButton({
    super.key,
    required this.models,
    this.activeModelId,
    this.activeModelLabel,
    this.activeProviderIcon,
    this.enabled = true,
    this.hasWarning = false,
    this.maxTriggerWidth = 220,
    this.onSelect,
    this.onPin,
    this.onSaveProviderKey,
    this.onOpenApiKeys,
    this.onDownloadLocalModel,
    this.trigger,
  });

  final Widget Function(BuildContext context, bool open)? trigger;
  final List<ModelChoice> models;
  final String? activeModelId;
  final String? activeModelLabel;
  final String? activeProviderIcon;
  final bool enabled;
  final bool hasWarning;
  final double maxTriggerWidth;
  final ValueChanged<String>? onSelect;
  final ValueChanged<String>? onPin;
  final ProviderKeySaver? onSaveProviderKey;
  final VoidCallback? onOpenApiKeys;
  final Future<void> Function(String modelId)? onDownloadLocalModel;

  @override
  State<ModelPickerButton> createState() => _ModelPickerButtonState();
}

class _ModelPickerButtonState extends State<ModelPickerButton> {
  final _menu = MenuController();

  void _toggle() {
    if (!widget.enabled) return;
    _menu.isOpen ? _menu.close() : _menu.open();
  }

  ModelChoice? _findActiveChoice() {
    final activeId = widget.activeModelId?.trim();
    if (activeId == null || activeId.isEmpty) return null;
    for (final choice in widget.models) {
      if (choice.id == activeId) return choice;
    }
    return null;
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final active = _findActiveChoice();
    final rawLabel = widget.activeModelLabel?.trim();
    final label = active?.label ??
        ((rawLabel != null && rawLabel.isNotEmpty) ? rawLabel : 'Select model');
    final unavailable =
        widget.hasWarning || (active != null && !active.available);

    Widget buildTrigger(bool open) =>
        widget.trigger?.call(context, open) ??
        Container(
          constraints: BoxConstraints(maxWidth: widget.maxTriggerWidth),
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
          decoration: BoxDecoration(
            color: open ? c.surfaceCard : c.surfaceSunk,
            borderRadius: BorderRadius.circular(999),
            border: Border.all(
              color: unavailable ? c.error : c.borderHairline,
            ),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(
                unavailable ? LucideIcons.triangleAlert : LucideIcons.sparkles,
                size: 13,
                color: unavailable ? c.error : c.textMuted,
              ),
              const SizedBox(width: 6),
              Flexible(
                child: Text(
                  label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w500,
                    color: c.textStrong,
                  ),
                ),
              ),
              if (widget.enabled) ...[
                const SizedBox(width: 4),
                Icon(
                  open ? LucideIcons.chevronUp : LucideIcons.chevronDown,
                  size: 13,
                  color: c.textMuted,
                ),
              ],
            ],
          ),
        );

    if (!widget.enabled) {
      return buildTrigger(false);
    }

    return MenuAnchor(
      controller: _menu,
      style: MenuStyle(
        backgroundColor: WidgetStatePropertyAll(c.surfaceCard),
        surfaceTintColor: const WidgetStatePropertyAll(Colors.transparent),
        shape: WidgetStatePropertyAll(
          RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(12),
            side: BorderSide(color: c.borderHairline),
          ),
        ),
      ),
      menuChildren: [
        if (widget.models.isEmpty)
          MenuItemButton(
            onPressed: widget.onOpenApiKeys,
            child: Text(
              widget.onOpenApiKeys != null
                  ? 'Configure AI providers…'
                  : 'No models available',
              style: UiType.textStyle(12.5, color: c.textMuted),
            ),
          ),
        for (final model in widget.models)
          MenuItemButton(
            key: ValueKey('model-choice:${model.id}'),
            onPressed: model.available && widget.onSelect != null
                ? () {
                    _menu.close();
                    widget.onSelect!(model.id);
                  }
                : null,
            leadingIcon: Icon(
              model.id == widget.activeModelId
                  ? LucideIcons.check
                  : (parseModelSection(model.section) == WireModelSection.local
                        ? LucideIcons.cpu
                        : LucideIcons.cloud),
              size: 14,
              color: model.id == widget.activeModelId ? c.accent : c.textMuted,
            ),
            child: Text(
              model.label,
              style: UiType.textStyle(
                13,
                weight: model.id == widget.activeModelId
                    ? FontWeight.w600
                    : FontWeight.w400,
                color: model.available ? c.textStrong : c.textSubtle,
              ),
            ),
          ),
      ],
      builder: (context, controller, _) => Semantics(
        button: true,
        label: 'Choose model: $label',
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: _toggle,
          child: buildTrigger(controller.isOpen),
        ),
      ),
    );
  }
}
