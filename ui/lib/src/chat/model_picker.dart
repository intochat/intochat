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

const Color _kAppleSurfaceTile1 = Color(0xFF272729);
const Color _kAppleSurfaceTile2 = Color(0xFF2A2A2C);
const Color _kApplePrimary = Color(0xFF0066CC);
const Color _kApplePrimaryOnDark = Color(0xFF2997FF);

Color _appleAccent(UiColors c) =>
    c.isDark ? _kApplePrimaryOnDark : _kApplePrimary;

Color _appleTile1(UiColors c) =>
    c.isDark ? _kAppleSurfaceTile1 : c.surfaceCard;

Color _appleTile2(UiColors c) =>
    c.isDark ? _kAppleSurfaceTile2 : c.surfaceSunk;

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

bool _isCloudSparkModel(ModelChoice choice) {
  final id = choice.id.toLowerCase();
  final label = choice.label.toLowerCase();
  return id == 'auto' ||
      id.contains('spark') ||
      id.startsWith('intochat/') ||
      label.contains('free spark') ||
      label.contains('intochat cloud');
}

typedef ProviderKeySaver = Future<void> Function(
  String providerId,
  String apiKey,
);

/// Calm status pill (`[Dot] Spark (Fast)` / `[Local] Qwen 7B`) that opens a
/// clean 3-row quick sheet anchored via [MenuAnchor].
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
        (widget.activeModelId == 'intochat/spark-free' ||
            widget.activeModelId == 'auto');
    final displayLabel = activeChoice?.label ??
        ((rawLabel != null && rawLabel.isNotEmpty)
            ? rawLabel
            : (isSpark ? 'Spark (Fast)' : 'Spark (Fast)'));
    final unavailable =
        widget.hasWarning || (activeChoice != null && !activeChoice.available);
    final unavailableNote = activeChoice?.note?.trim();
    final tooltipText = unavailable
        ? (unavailableNote != null && unavailableNote.isNotEmpty
              ? '$displayLabel — $unavailableNote'
              : '$displayLabel — unavailable (click to switch model)')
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

class _PickerChipTrigger extends StatefulWidget {
  const _PickerChipTrigger({
    required this.label,
    required this.isLocal,
    required this.isSpark,
    required this.open,
    required this.unavailable,
    required this.interactive,
    required this.maxWidth,
    required this.tooltip,
  });

  final String label;
  final bool isLocal;
  final bool isSpark;
  final bool open;
  final bool unavailable;
  final bool interactive;
  final double maxWidth;
  final String tooltip;

  @override
  State<_PickerChipTrigger> createState() => _PickerChipTriggerState();
}

class _PickerChipTriggerState extends State<_PickerChipTrigger> {
  bool _hovered = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final accent = _appleAccent(c);
    final unavailable = widget.unavailable;
    final bg = unavailable
        ? c.errorBg
        : (widget.open || _hovered ? _appleTile2(c) : _appleTile1(c));
    final borderColor = unavailable
        ? c.error.withValues(alpha: 0.45)
        : (widget.open ? accent : c.borderHairline);

    return Tooltip(
      message: widget.tooltip,
      child: MouseRegion(
        onEnter: widget.interactive
            ? (_) => setState(() => _hovered = true)
            : null,
        onExit: widget.interactive
            ? (_) => setState(() => _hovered = false)
            : null,
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: widget.maxWidth, minHeight: 30),
          child: AnimatedContainer(
            duration: tokens.fast,
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
            decoration: BoxDecoration(
              color: bg,
              borderRadius: BorderRadius.circular(999),
              border: Border.all(color: borderColor),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                if (unavailable)
                  Icon(
                    LucideIcons.triangleAlert,
                    key: const ValueKey('model-pill-warning-icon'),
                    size: 13,
                    color: c.error,
                  )
                else if (widget.isLocal)
                  Container(
                    key: const ValueKey('model-pill-local-badge'),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 5,
                      vertical: 1,
                    ),
                    decoration: BoxDecoration(
                      color: c.done.withValues(alpha: 0.16),
                      borderRadius: BorderRadius.circular(999),
                    ),
                    child: Text(
                      'Local',
                      style: UiType.textStyle(
                        10.5,
                        weight: FontWeight.w600,
                        color: c.done,
                        height: 1.2,
                      ),
                    ),
                  )
                else
                  Container(
                    key: const ValueKey('model-pill-status-dot'),
                    width: 7,
                    height: 7,
                    decoration: BoxDecoration(
                      shape: BoxShape.circle,
                      color: widget.isSpark ? accent : c.done,
                    ),
                  ),
                const SizedBox(width: 6),
                Flexible(
                  child: Text(
                    widget.label,
                    key: const ValueKey('model-pill-label'),
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12.5,
                      weight: FontWeight.w500,
                      color: unavailable ? c.error : c.textStrong,
                      height: 1.2,
                    ),
                  ),
                ),
                if (widget.interactive) ...[
                  const SizedBox(width: 4),
                  Icon(
                    widget.open
                        ? LucideIcons.chevronUp
                        : LucideIcons.chevronDown,
                    size: 13,
                    color: unavailable ? c.error : c.textMuted,
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );
  }
}
