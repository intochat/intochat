import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../theme/ui_colors.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import '../theme/brand_visuals.dart';
import '../theme/wire_node_values.dart';
export '../theme/wire_node_values.dart'
    show isApiKeyModelNote, resolveKeyedProviderId;

enum _AbilityFilter {
  all('All', null),
  tools('Tools', WireModelAbility.tools),
  vision('Vision', WireModelAbility.vision),
  voice('Voice', WireModelAbility.voice);

  const _AbilityFilter(this.label, this.ability);

  final String label;
  final WireModelAbility? ability;
}

typedef ProviderKeySaver = Future<void> Function(
  String providerId,
  String apiKey,
);

/// Always-visible active model pill that opens a [ModelPickerPopover] anchored
/// via [MenuAnchor] when model choices are available.
class ModelPickerButton extends StatefulWidget {
  const ModelPickerButton({
    super.key,
    required this.models,
    this.activeModelId,
    this.activeModelLabel,
    this.activeProviderIcon,
    this.enabled = true,
    this.hasWarning = false,
    this.maxTriggerWidth = 200,
    this.onSelect,
    this.onPin,
    this.onSaveProviderKey,
    this.onOpenApiKeys,
    this.trigger,
  });

  /// Optional custom trigger widget. When omitted, renders the always-visible
  /// Warm Ink & Paper model pill chip.
  final Widget Function(BuildContext context, bool open)? trigger;

  final List<ModelChoice> models;
  final String? activeModelId;
  final String? activeModelLabel;
  final String? activeProviderIcon;
  final bool enabled;

  /// Shows an unavailable/warning indicator on the pill (e.g. when the active
  /// model or provider is not ready).
  final bool hasWarning;

  /// Maximum width of the default model pill chip so narrow headers/composers
  /// never overflow.
  final double maxTriggerWidth;

  final ValueChanged<String>? onSelect;
  final ValueChanged<String>? onPin;

  /// Optional callback enabling 1-click inline BYOK API key entry directly
  /// inside the model picker when tapping a locked cloud model.
  final ProviderKeySaver? onSaveProviderKey;

  /// Optional callback jumping directly to `Settings -> Vault & API keys`.
  final VoidCallback? onOpenApiKeys;

  @override
  State<ModelPickerButton> createState() => _ModelPickerButtonState();
}

class _ModelPickerButtonState extends State<ModelPickerButton> {
  final _menu = MenuController();
  int _openEpoch = 0;

  bool get _canOpen =>
      widget.enabled &&
      widget.models.isNotEmpty &&
      (widget.onSelect != null || widget.onPin != null);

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
    final displayLabel =
        activeChoice?.label ??
        ((rawLabel != null && rawLabel.isNotEmpty) ? rawLabel : 'Choose model');
    final rawIcon = widget.activeProviderIcon?.trim();
    final iconKey =
        activeChoice?.icon ??
        ((rawIcon != null && rawIcon.isNotEmpty) ? rawIcon : null);
    final spec = BrandVisuals.fromNode(label: displayLabel, iconKey: iconKey);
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
            spec: spec,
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
        backgroundColor: WidgetStatePropertyAll(c.surfaceCard),
        surfaceTintColor: const WidgetStatePropertyAll(Colors.transparent),
        padding: const WidgetStatePropertyAll(EdgeInsets.zero),
        elevation: const WidgetStatePropertyAll(8),
        shadowColor: WidgetStatePropertyAll(
          Colors.black.withValues(alpha: c.isDark ? 0.45 : 0.16),
        ),
        shape: WidgetStatePropertyAll(
          RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(UiTokens.of(context).panel),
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
                    spec: spec,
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
    required this.spec,
    required this.open,
    required this.unavailable,
    required this.interactive,
    required this.maxWidth,
    required this.tooltip,
  });

  final BrandVisualSpec spec;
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
    final unavailable = widget.unavailable;
    final bg = unavailable
        ? c.errorBg
        : (widget.open || _hovered ? c.surfaceSunk : c.surfaceCard);
    final borderColor = unavailable
        ? c.error.withValues(alpha: 0.45)
        : (widget.open ? c.accent : c.borderInput);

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
              borderRadius: BorderRadius.circular(tokens.button),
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
                else
                  IcBrandIcon(spec: widget.spec, size: 14),
                const SizedBox(width: 6),
                Flexible(
                  child: Text(
                    widget.spec.label,
                    key: const ValueKey('model-pill-label'),
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12.5,
                      weight: FontWeight.w600,
                      color: unavailable ? c.error : c.textStrong,
                      height: 1.2,
                    ),
                  ),
                ),
                if (widget.interactive) ...[
                  const SizedBox(width: 5),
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

/// Popover body listing Local and Cloud model choices with an ability filter,
/// availability notes, pin-as-default action, and optional download progress.
class ModelPickerPopover extends StatefulWidget {
  const ModelPickerPopover({
    super.key,
    required this.models,
    this.activeModelId,
    this.onSelect,
    this.onPin,
    this.onSaveProviderKey,
    this.onOpenApiKeys,
    this.trigger,
  });

  /// Draws what opens the picker (a header "…" button) instead of the model chip.
  final Widget Function(BuildContext context, bool open)? trigger;

  final List<ModelChoice> models;
  final String? activeModelId;
  final ValueChanged<String>? onSelect;
  final ValueChanged<String>? onPin;
  final ProviderKeySaver? onSaveProviderKey;
  final VoidCallback? onOpenApiKeys;

  @override
  State<ModelPickerPopover> createState() => _ModelPickerPopoverState();
}

class _ModelPickerPopoverState extends State<ModelPickerPopover> {
  _AbilityFilter _filter = _AbilityFilter.all;
  ModelChoice? _unlockingChoice;
  final TextEditingController _apiKeyCtrl = TextEditingController();
  bool _savingKey = false;
  String? _keyError;

  @override
  void dispose() {
    _apiKeyCtrl.dispose();
    super.dispose();
  }

  Future<void> _submitInlineKey() async {
    final target = _unlockingChoice;
    final saver = widget.onSaveProviderKey;
    if (target == null || saver == null || _savingKey) return;
    final providerId = resolveKeyedProviderId(target);
    final key = _apiKeyCtrl.text.trim();
    if (providerId == null || key.isEmpty) {
      setState(() => _keyError = 'Paste a valid API key.');
      return;
    }
    setState(() {
      _savingKey = true;
      _keyError = null;
    });
    try {
      await saver(providerId, key);
      if (mounted && widget.onSelect != null) {
        widget.onSelect!(target.id);
      }
    } catch (_) {
      if (mounted) {
        setState(() {
          _savingKey = false;
          _keyError =
              'Could not save key. Save your brain first or check Vault.';
        });
      }
    }
  }

  bool _matchesFilter(ModelChoice choice) {
    final requiredAbility = _filter.ability;
    if (requiredAbility == null) return true;
    final abilities = choice.abilities;
    if (abilities == null || abilities.isEmpty) return false;
    return abilities.any(
      (ability) => parseModelAbility(ability) == requiredAbility,
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final viewport = MediaQuery.sizeOf(context);
    final width = math.min(340.0, math.max(240.0, viewport.width - 32));
    final maxListHeight = math.min(
      360.0,
      math.max(180.0, viewport.height * 0.5),
    );

    final filtered = [
      for (final choice in widget.models)
        if (_matchesFilter(choice)) choice,
    ];
    final local = [
      for (final choice in filtered)
        if (parseModelSection(choice.section) == WireModelSection.local) choice,
    ];
    final cloud = [
      for (final choice in filtered)
        if (parseModelSection(choice.section) == WireModelSection.cloud) choice,
    ];

    if (_unlockingChoice case final ModelChoice target) {
      final providerId = resolveKeyedProviderId(target) ?? 'provider';
      return SizedBox(
        width: width,
        child: Padding(
          padding: const EdgeInsets.all(12),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  GestureDetector(
                    key: const ValueKey('model-picker-inline-key-back'),
                    onTap: _savingKey
                        ? null
                        : () => setState(() {
                            _unlockingChoice = null;
                            _apiKeyCtrl.clear();
                            _keyError = null;
                          }),
                    child: Icon(
                      LucideIcons.arrowLeft,
                      size: 15,
                      color: c.textMuted,
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      'Unlock ${target.label}',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 6),
              Text(
                'Paste your ${providerId.toUpperCase()} API key to seal in your personal Brain Vault.',
                style: UiType.textStyle(11.5, color: c.textMuted),
              ),
              const SizedBox(height: 10),
              TextField(
                key: const ValueKey('model-picker-inline-key-input'),
                controller: _apiKeyCtrl,
                obscureText: true,
                autofocus: true,
                enabled: !_savingKey,
                onSubmitted: (_) => _submitInlineKey(),
                style: UiType.textStyle(12.5, color: c.textStrong),
                decoration: InputDecoration(
                  isDense: true,
                  hintText: 'API key…',
                  hintStyle: UiType.textStyle(12.5, color: c.textSubtle),
                  contentPadding: const EdgeInsets.symmetric(
                    horizontal: 10,
                    vertical: 9,
                  ),
                  filled: true,
                  fillColor: c.surfaceSunk,
                  border: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(
                      UiTokens.of(context).sm,
                    ),
                    borderSide: BorderSide(color: c.borderInput),
                  ),
                ),
              ),
              if (_keyError != null) ...[
                const SizedBox(height: 6),
                Text(_keyError!, style: UiType.textStyle(11.5, color: c.error)),
              ],
              const SizedBox(height: 10),
              Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  if (widget.onOpenApiKeys != null)
                    Flexible(
                      child: TextButton(
                        key: const ValueKey('model-picker-open-vault-btn'),
                        style: TextButton.styleFrom(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 6,
                            vertical: 6,
                          ),
                          minimumSize: Size.zero,
                          tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                        ),
                        onPressed: _savingKey ? null : widget.onOpenApiKeys,
                        child: Text(
                          'Vault & API keys →',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(
                            11.5,
                            weight: FontWeight.w600,
                            color: c.accent,
                          ),
                        ),
                      ),
                    )
                  else
                    const SizedBox.shrink(),
                  const SizedBox(width: 8),
                  FilledButton(
                    key: const ValueKey('model-picker-save-key-btn'),
                    style: FilledButton.styleFrom(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 12,
                        vertical: 8,
                      ),
                      minimumSize: Size.zero,
                      tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                    ),
                    onPressed: _savingKey ? null : _submitInlineKey,
                    child: Text(
                      _savingKey ? 'Saving…' : 'Save & Use',
                      style: UiType.textStyle(
                        12,
                        weight: FontWeight.w600,
                        color: Colors.white,
                      ),
                    ),
                  ),
                ],
              ),
            ],
          ),
        ),
      );
    }

    return SizedBox(
      width: width,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(10, 10, 10, 6),
            child: _AbilityFilterBar(
              selected: _filter,
              onChanged: (next) => setState(() => _filter = next),
            ),
          ),
          if (widget.onSelect != null || widget.onPin != null)
            Padding(
              padding: const EdgeInsets.fromLTRB(12, 0, 12, 8),
              child: Text(
                widget.onPin != null
                    ? 'Click a model to use for this chat, or set as default.'
                    : 'Click a model to use for this chat.',
                style: UiType.textStyle(11.5, color: c.textMuted),
              ),
            ),
          Container(height: 1, color: c.borderHairline),
          ConstrainedBox(
            constraints: BoxConstraints(maxHeight: maxListHeight),
            child: SingleChildScrollView(
              primary: false,
              padding: const EdgeInsets.symmetric(vertical: 6),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  if (local.isEmpty && cloud.isEmpty)
                    Padding(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 14,
                        vertical: 16,
                      ),
                      child: Text(
                        'No matching models',
                        style: UiType.textStyle(12.5, color: c.textMuted),
                      ),
                    ),
                  if (local.isNotEmpty) ...[
                    const _SectionHeader(title: 'Local'),
                    for (final choice in local)
                      _ModelChoiceRow(
                        choice: choice,
                        active: choice.id == widget.activeModelId,
                        onSelect: widget.onSelect,
                        onPin: widget.onPin,
                        onUnlockKey:
                            (widget.onSaveProviderKey != null &&
                                resolveKeyedProviderId(choice) != null)
                            ? () => setState(() {
                                _unlockingChoice = choice;
                                _apiKeyCtrl.clear();
                                _keyError = null;
                              })
                            : widget.onOpenApiKeys,
                      ),
                  ],
                  if (cloud.isNotEmpty) ...[
                    if (local.isNotEmpty) const SizedBox(height: 6),
                    const _SectionHeader(title: 'Cloud'),
                    for (final choice in cloud)
                      _ModelChoiceRow(
                        choice: choice,
                        active: choice.id == widget.activeModelId,
                        onSelect: widget.onSelect,
                        onPin: widget.onPin,
                        onUnlockKey:
                            (widget.onSaveProviderKey != null &&
                                resolveKeyedProviderId(choice) != null)
                            ? () => setState(() {
                                _unlockingChoice = choice;
                                _apiKeyCtrl.clear();
                                _keyError = null;
                              })
                            : widget.onOpenApiKeys,
                      ),
                  ],
                ],
              ),
            ),
          ),
          if (widget.onOpenApiKeys != null) ...[
            Container(height: 1, color: c.borderHairline),
            MouseRegion(
              cursor: SystemMouseCursors.click,
              child: GestureDetector(
                key: const ValueKey('model-picker-footer-api-keys'),
                behavior: HitTestBehavior.opaque,
                onTap: widget.onOpenApiKeys,
                child: Padding(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 12,
                    vertical: 8,
                  ),
                  child: Row(
                    children: [
                      Icon(LucideIcons.keyRound, size: 13, color: c.accent),
                      const SizedBox(width: 7),
                      Expanded(
                        child: Text(
                          'Manage Vault & API keys',
                          style: UiType.textStyle(
                            12,
                            weight: FontWeight.w600,
                            color: c.accent,
                          ),
                        ),
                      ),
                      Icon(
                        LucideIcons.chevronRight,
                        size: 13,
                        color: c.textMuted,
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class _AbilityFilterBar extends StatelessWidget {
  const _AbilityFilterBar({required this.selected, required this.onChanged});

  final _AbilityFilter selected;
  final ValueChanged<_AbilityFilter> onChanged;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.all(3),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        children: [
          for (final filter in _AbilityFilter.values)
            Expanded(
              child: MouseRegion(
                cursor: SystemMouseCursors.click,
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: () => onChanged(filter),
                  child: AnimatedContainer(
                    duration: UiTokens.of(context).fast,
                    padding: const EdgeInsets.symmetric(vertical: 5),
                    decoration: BoxDecoration(
                      color: filter == selected
                          ? c.surfaceCard
                          : Colors.transparent,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).xs,
                      ),
                      border: filter == selected
                          ? Border.all(color: c.borderHairline)
                          : null,
                    ),
                    child: Center(
                      child: Text(
                        filter.label,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          11.5,
                          weight: filter == selected
                              ? FontWeight.w600
                              : FontWeight.w500,
                          color: filter == selected
                              ? c.textStrong
                              : c.textMuted,
                        ),
                      ),
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }
}

class _SectionHeader extends StatelessWidget {
  const _SectionHeader({required this.title});

  final String title;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(12, 4, 12, 4),
      child: Text(
        title,
        style: UiType.textStyle(
          12,
          weight: FontWeight.w600,
          color: c.textSubtle,
        ),
      ),
    );
  }
}

class _ModelChoiceRow extends StatefulWidget {
  const _ModelChoiceRow({
    required this.choice,
    required this.active,
    this.onSelect,
    this.onPin,
    this.onUnlockKey,
  });

  final ModelChoice choice;
  final bool active;
  final ValueChanged<String>? onSelect;
  final ValueChanged<String>? onPin;
  final VoidCallback? onUnlockKey;

  @override
  State<_ModelChoiceRow> createState() => _ModelChoiceRowState();
}

class _ModelChoiceRowState extends State<_ModelChoiceRow> {
  bool _hovered = false;

  static (IconData, String)? _abilityIcon(String ability) =>
      switch (parseModelAbility(ability)) {
        WireModelAbility.tools => (LucideIcons.wrench, 'Tools'),
        WireModelAbility.vision => (LucideIcons.eye, 'Vision'),
        WireModelAbility.voice => (LucideIcons.mic, 'Voice'),
        WireModelAbility.reasoning => (LucideIcons.sparkles, 'Reasoning'),
        null => null,
      };

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final choice = widget.choice;
    final note = choice.note?.trim();
    final hasNote = note != null && note.isNotEmpty;
    final isInstallable = !choice.available && isInstallableModelNote(note);
    final canUnlockKey =
        !choice.available &&
        !isInstallable &&
        widget.onUnlockKey != null &&
        (isApiKeyModelNote(note) || resolveKeyedProviderId(choice) != null);
    final canChoose =
        (choice.available || isInstallable) && widget.onSelect != null;
    final canInteract = canChoose || canUnlockKey;
    final canPin = (choice.available || isInstallable) && widget.onPin != null;
    final spec = BrandVisuals.fromNode(
      label: choice.label,
      iconKey: choice.icon,
    );
    final abilities = [
      for (final ability in choice.abilities ?? const <String>[])
        ?_abilityIcon(ability),
    ];
    final progress = choice.progress;

    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1),
      child: MouseRegion(
        onEnter: canInteract ? (_) => setState(() => _hovered = true) : null,
        onExit: canInteract ? (_) => setState(() => _hovered = false) : null,
        child: Container(
          key: ValueKey('model-row:${choice.id}'),
          decoration: BoxDecoration(
            color: widget.active
                ? c.accentTint
                : (_hovered && canInteract
                      ? c.surfaceSunk
                      : Colors.transparent),
            borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                children: [
                  Expanded(
                    child: MouseRegion(
                      cursor: canInteract
                          ? SystemMouseCursors.click
                          : SystemMouseCursors.basic,
                      child: GestureDetector(
                        behavior: HitTestBehavior.opaque,
                        onTap: canChoose
                            ? () => widget.onSelect!(choice.id)
                            : (canUnlockKey ? widget.onUnlockKey : null),
                        child: Padding(
                          padding: const EdgeInsets.fromLTRB(8, 7, 6, 7),
                          child: Opacity(
                            opacity: choice.available ? 1.0 : 0.55,
                            child: Row(
                              crossAxisAlignment: CrossAxisAlignment.center,
                              children: [
                                IcBrandIcon(spec: spec, size: 16),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Column(
                                    mainAxisSize: MainAxisSize.min,
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Row(
                                        children: [
                                          Flexible(
                                            child: Text(
                                              choice.label,
                                              maxLines: 1,
                                              overflow: TextOverflow.ellipsis,
                                              style: UiType.textStyle(
                                                13,
                                                weight: widget.active
                                                    ? FontWeight.w600
                                                    : FontWeight.w500,
                                                color: c.textStrong,
                                              ),
                                            ),
                                          ),
                                          if (widget.active) ...[
                                            const SizedBox(width: 5),
                                            Icon(
                                              LucideIcons.check,
                                              size: 13,
                                              color: c.accent,
                                            ),
                                            const SizedBox(width: 4),
                                            Text(
                                              'This chat',
                                              style: UiType.textStyle(
                                                11.5,
                                                weight: FontWeight.w600,
                                                color: c.accent,
                                              ),
                                            ),
                                          ],
                                        ],
                                      ),
                                      if (hasNote) ...[
                                        const SizedBox(height: 1),
                                        Text(
                                          canUnlockKey
                                              ? '$note · Click to add →'
                                              : note,
                                          maxLines: 2,
                                          overflow: TextOverflow.ellipsis,
                                          style: UiType.textStyle(
                                            11.5,
                                            weight: canUnlockKey
                                                ? FontWeight.w600
                                                : FontWeight.w400,
                                            color: canUnlockKey
                                                ? c.accent
                                                : c.textMuted,
                                          ),
                                        ),
                                      ],
                                    ],
                                  ),
                                ),
                                if (abilities.isNotEmpty) ...[
                                  const SizedBox(width: 6),
                                  Row(
                                    mainAxisSize: MainAxisSize.min,
                                    children: [
                                      for (
                                        var i = 0;
                                        i < abilities.length;
                                        i++
                                      ) ...[
                                        if (i > 0) const SizedBox(width: 4),
                                        Tooltip(
                                          message: abilities[i].$2,
                                          child: Icon(
                                            abilities[i].$1,
                                            size: 12.5,
                                            color: c.textMuted,
                                          ),
                                        ),
                                      ],
                                    ],
                                  ),
                                ],
                              ],
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
                  if (isInstallable && widget.onSelect != null)
                    Padding(
                      padding: const EdgeInsets.only(right: 4),
                      child: Tooltip(
                        message: 'Install ${choice.label}',
                        child: Semantics(
                          container: true,
                          button: true,
                          enabled: true,
                          label: 'Install ${choice.label}',
                          child: MouseRegion(
                            cursor: SystemMouseCursors.click,
                            child: GestureDetector(
                              key: ValueKey('model-install:${choice.id}'),
                              behavior: HitTestBehavior.opaque,
                              onTap: () => widget.onSelect!(choice.id),
                              child: Container(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 7,
                                  vertical: 4,
                                ),
                                decoration: BoxDecoration(
                                  color: c.accentTint,
                                  borderRadius: BorderRadius.circular(
                                    UiTokens.of(context).xs,
                                  ),
                                  border: Border.all(
                                    color: c.accent.withValues(alpha: 0.35),
                                  ),
                                ),
                                child: Row(
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Icon(
                                      LucideIcons.download,
                                      size: 11.5,
                                      color: c.accent,
                                    ),
                                    const SizedBox(width: 4),
                                    Text(
                                      'Install',
                                      style: UiType.textStyle(
                                        12,
                                        weight: FontWeight.w600,
                                        color: c.accent,
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                            ),
                          ),
                        ),
                      ),
                    ),
                  if (widget.onPin != null)
                    Padding(
                      padding: const EdgeInsets.only(right: 6),
                      child: Tooltip(
                        message: 'Set ${choice.label} as default for new chats',
                        child: Semantics(
                          container: true,
                          button: true,
                          enabled: canPin,
                          label: 'Set ${choice.label} as default',
                          child: MouseRegion(
                            cursor: canPin
                                ? SystemMouseCursors.click
                                : MouseCursor.defer,
                            child: GestureDetector(
                              key: ValueKey('model-pin:${choice.id}'),
                              behavior: HitTestBehavior.opaque,
                              onTap: canPin
                                  ? () => widget.onPin!(choice.id)
                                  : null,
                              child: Container(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 7,
                                  vertical: 4,
                                ),
                                decoration: BoxDecoration(
                                  color: _hovered && canPin
                                      ? c.surfaceCard
                                      : c.surfaceSunk,
                                  borderRadius: BorderRadius.circular(
                                    UiTokens.of(context).xs,
                                  ),
                                  border: Border.all(
                                    color: canPin
                                        ? c.borderHairline
                                        : c.borderHairline.withValues(
                                            alpha: 0.45,
                                          ),
                                  ),
                                ),
                                child: Row(
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Icon(
                                      LucideIcons.pin,
                                      size: 11.5,
                                      color: canPin
                                          ? c.textMuted
                                          : c.textSubtle.withValues(
                                              alpha: 0.45,
                                            ),
                                    ),
                                    const SizedBox(width: 4),
                                    Text(
                                      'Default',
                                      style: UiType.textStyle(
                                        11.5,
                                        weight: FontWeight.w500,
                                        color: canPin
                                            ? c.textMuted
                                            : c.textSubtle.withValues(
                                                alpha: 0.45,
                                              ),
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                            ),
                          ),
                        ),
                      ),
                    ),
                ],
              ),
              if (progress != null)
                Padding(
                  padding: const EdgeInsets.fromLTRB(8, 0, 8, 5),
                  child: ClipRRect(
                    borderRadius: BorderRadius.circular(999),
                    child: LinearProgressIndicator(
                      value: progress.isNaN ? null : progress.clamp(0.0, 1.0),
                      minHeight: 3,
                      color: c.accent,
                      backgroundColor: c.surfaceSunk,
                    ),
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}
