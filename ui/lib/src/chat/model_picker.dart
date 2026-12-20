import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../theme/colors/ui_colors.dart';
import '../theme/icons/brand_visuals.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_tokens.dart';
import '../wire/wire.dart';
export '../wire/wire.dart' show isApiKeyModelNote, resolveKeyedProviderId;

part 'model_picker_sheet.dart';
part 'model_picker_trigger.dart';
part 'model_picker_popover_build.dart';
part 'model_picker_inline_key.dart';
part 'model_picker_rows.dart';
part 'model_picker_choice_row.dart';

final Color _kApplePrimary = UiColors.intochatLight.accent;

Color _appleAccent(UiColors c) => c.accent;

Color _appleTile1(UiColors c) => c.surfaceCard;

Color _appleTile2(UiColors c) => c.surfaceSunk;

class _SuggestedLocalGguf {
  const _SuggestedLocalGguf({
    required this.id,
    required this.label,
    required this.sizeLabel,
    required this.ramLabel,
  });

  final String id;
  final String label;
  final String sizeLabel;
  final String ramLabel;
}

const _kSuggestedLocalGgufs = <_SuggestedLocalGguf>[
  _SuggestedLocalGguf(
    id: 'local/llama-3.2-3b-instruct-q4_k_m.gguf',
    label: 'Llama 3.2 3B Instruct',
    sizeLabel: '2.0 GB GGUF',
    ramLabel: '4 GB RAM',
  ),
  _SuggestedLocalGguf(
    id: 'local/gemma-3-4b-it-q4_k_m.gguf',
    label: 'Gemma 3 4B',
    sizeLabel: '2.6 GB GGUF',
    ramLabel: '6 GB RAM',
  ),
  _SuggestedLocalGguf(
    id: 'local/qwen2.5-7b-instruct-q4_k_m.gguf',
    label: 'Qwen 2.5 7B Instruct',
    sizeLabel: '4.7 GB GGUF',
    ramLabel: '8 GB RAM',
  ),
];

bool _isCloudSparkModel(ModelChoice choice) => isCloudSparkModelChoice(choice);

const Set<String> _kAntigravityModelIds = <String>{
  'gemini-4-neon-low',
  'gemini-4-carbon-low',
  'gemini-helium-low',
};

bool _isAntigravityModel(ModelChoice choice) {
  final lower = choice.id.toLowerCase();
  return _kAntigravityModelIds.contains(lower) ||
      lower.startsWith('antigravity/');
}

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
  int _openEpoch = 0;

  bool get _canOpen => widget.enabled;

  void _toggle() {
    if (!_canOpen) return;
    if (_menu.isOpen) {
      _menu.close();
    } else {
      _menu.open();
    }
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
    final activeChoice = _findActiveChoice();
    final rawLabel = widget.activeModelLabel?.trim();
    final isLocal =
        activeChoice != null &&
        parseModelSection(activeChoice.section) == WireModelSection.local;
    final isSpark =
        (activeChoice != null && _isCloudSparkModel(activeChoice)) ||
        isAutoOrSparkModelId(widget.activeModelId);
    final displayLabel =
        activeChoice?.label ??
        ((rawLabel != null && rawLabel.isNotEmpty)
            ? rawLabel
            : (isSpark ? 'Spark (Fast)' : 'Spark (Fast)'));
    final unavailable =
        widget.hasWarning || (activeChoice != null && !activeChoice.available);
    final unavailableNote = activeChoice?.note?.trim();
    final tooltipText = unavailable
        ? (unavailableNote != null && unavailableNote.isNotEmpty
              ? '$displayLabel Ã¢â‚¬â€ $unavailableNote'
              : '$displayLabel Ã¢â‚¬â€ unavailable (click to switch model)')
        : 'Model: $displayLabel (click to switch)';

    if (!_canOpen) {
      return widget.trigger?.call(context, false) ??
          _PickerChipTrigger(
            label: displayLabel,
            isLocal: isLocal,
            isSpark: isSpark,
            open: false,
            unavailable: unavailable,
            interactive: false,
            maxWidth: widget.maxTriggerWidth,
            tooltip: tooltipText,
          );
    }

    return MenuAnchor(
      controller: _menu,
      onOpen: () => setState(() => _openEpoch++),
      style: MenuStyle(
        backgroundColor: WidgetStatePropertyAll(_appleTile1(c)),
        surfaceTintColor: const WidgetStatePropertyAll(Colors.transparent),
        padding: const WidgetStatePropertyAll(EdgeInsets.zero),
        elevation: const WidgetStatePropertyAll(10),
        shadowColor: WidgetStatePropertyAll(
          Colors.black.withValues(alpha: c.isDark ? 0.5 : 0.16),
        ),
        shape: WidgetStatePropertyAll(
          RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(14),
            side: BorderSide(color: c.borderHairline),
          ),
        ),
      ),
      menuChildren: [
        ModelPickerPopover(
          key: ValueKey('model-picker-popover:$_openEpoch'),
          models: widget.models,
          activeModelId: widget.activeModelId,
          onSelect: widget.onSelect == null
              ? null
              : (id) {
                  _menu.close();
                  widget.onSelect!(id);
                },
          onPin: widget.onPin == null
              ? null
              : (id) {
                  _menu.close();
                  widget.onPin!(id);
                },
          onSaveProviderKey: widget.onSaveProviderKey == null
              ? null
              : (providerId, apiKey) async {
                  await widget.onSaveProviderKey!(providerId, apiKey);
                  if (mounted && widget.onSelect == null) {
                    _menu.close();
                  }
                },
          onOpenApiKeys: widget.onOpenApiKeys == null
              ? null
              : () {
                  _menu.close();
                  widget.onOpenApiKeys!();
                },
          onDownloadLocalModel: widget.onDownloadLocalModel,
        ),
      ],
      builder: (context, controller, _) => Semantics(
        container: true,
        button: true,
        enabled: true,
        label: unavailable
            ? 'Model unavailable: $displayLabel. Choose model'
            : 'Choose model: $displayLabel',
        child: FocusableActionDetector(
          mouseCursor: SystemMouseCursors.click,
          actions: {
            ActivateIntent: CallbackAction<ActivateIntent>(
              onInvoke: (_) {
                _toggle();
                return null;
              },
            ),
          },
          child: GestureDetector(
            behavior: HitTestBehavior.opaque,
            onTap: _toggle,
            child: widget.trigger != null
                ? widget.trigger!(context, controller.isOpen)
                : _PickerChipTrigger(
                    label: displayLabel,
                    isLocal: isLocal,
                    isSpark: isSpark,
                    open: controller.isOpen,
                    unavailable: unavailable,
                    interactive: true,
                    maxWidth: widget.maxTriggerWidth,
                    tooltip: tooltipText,
                  ),
          ),
        ),
      ),
    );
  }
}

