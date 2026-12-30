import 'dart:async';

import 'package:file_selector/file_selector.dart' as file_selector;
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_hover_hint.dart';
import 'package:intochat_os_flutter_shell/runtime/host/layout_view_host.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

typedef AttachmentFilePicker = Future<List<String>> Function();

abstract final class IcV8ViewHost {
  static AttachmentFilePicker attachmentFilePicker =
      _defaultAttachmentFilePicker;

  static Future<List<String>> _defaultAttachmentFilePicker() async {
    final files = await file_selector.openFiles();
    return [
      for (final file in files)
        if (file.path.trim().isNotEmpty)
          file.path.trim()
        else if (file.name.trim().isNotEmpty)
          file.name.trim(),
    ];
  }

  static Future<void> _pickAndDispatchAttachments(
    UiCommand onAttach,
    void Function(UiCommand command) onDispatch,
  ) async {
    try {
      final paths = await attachmentFilePicker();
      for (final raw in paths) {
        final path = raw.trim();
        if (path.isNotEmpty) {
          onDispatch(onAttach.withValue(path));
        }
      }
    } catch (_) {
      // Leave composer state unchanged if the native file dialog fails.
    }
  }

  static Widget build({
    required UiV8ControlNode node,
    required UiNodeBuilder child,
    required void Function(UiCommand command) onDispatch,
  }) => switch (node) {
    ToggleButtonUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcToggleButton(
              semanticsId: n.key,
              label: n.label,
              isPressed: n.isPressed,
              icon: n.icon,
              size: n.size,
              tooltip: n.tooltip,
              onChanged: n.enabled && n.onToggle != null
                  ? (v) => onDispatch(n.onToggle!.withValue('$v'))
                  : null,
            ),
    SplitButtonUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : _withTooltip(
              n.tooltip,
              IcSplitButton(
                semanticsId: n.key,
                label: n.label,
                tone: n.tone,
                icon: n.icon,
                size: n.size,
                loading: n.loading,
                items: _toMenuItems(n.items, n.onSelectItem, onDispatch),
                onPressed: n.enabled && n.command != null
                    ? () => onDispatch(n.command!)
                    : null,
                onSelected: n.enabled
                    ? (item) {
                        if (n.onSelectItem != null) {
                          onDispatch(n.onSelectItem!.withValue(item.id));
                        }
                      }
                    : null,
              ),
            ),
    DropDownButtonUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : _withTooltip(
              n.tooltip,
              IcDropDownButton(
                semanticsId: n.key,
                label: n.label,
                tone: n.tone,
                icon: n.icon,
                size: n.size,
                enabled: n.enabled,
                items: _toMenuItems(n.items, n.onSelectItem, onDispatch),
                onSelected: n.enabled
                    ? (item) {
                        if (n.onSelectItem != null) {
                          onDispatch(n.onSelectItem!.withValue(item.id));
                        }
                      }
                    : null,
              ),
            ),
    ButtonGroupUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : _withTooltip(
              n.tooltip,
              IcButtonGroup(
                semanticsId: n.key,
                selectedId: n.selectedId,
                size: n.size,
                enabled: n.enabled,
                items: [
                  for (final it in n.items)
                    IcButtonGroupItem(
                      id: it.id,
                      label: it.label,
                      icon: it.icon,
                      disabled: it.disabled,
                    ),
                ],
                onSelected: n.enabled && n.onSelect != null
                    ? (id) => onDispatch(n.onSelect!.withValue(id))
                    : null,
              ),
            ),
    MenuFlyoutUiNode n =>
      !n.open
          ? const SizedBox.shrink()
          : IcMenuFlyout(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              items: _toMenuItems(n.items, n.onSelect, onDispatch),
              onSelected: (item) {
                if (n.onSelect != null) {
                  onDispatch(n.onSelect!.withValue(item.id));
                }
              },
            ),
    SearchBoxUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : _withTooltip(
              n.tooltip,
              IcTextBox(
                semanticsId: n.key,
                kind: IcTextBoxKind.search,
                value: n.value,
                placeholder: n.placeholder ?? 'Search…',
                shortcutHint: n.shortcutHint,
                enabled: n.enabled,
                autofocus: n.autofocus,
                onChanged: n.liveChange && (n.onChange ?? n.onSubmit) != null
                    ? (v) =>
                          onDispatch((n.onChange ?? n.onSubmit)!.withValue(v))
                    : null,
                onSubmitted: n.onSubmit != null
                    ? (v) => onDispatch(n.onSubmit!.withValue(v))
                    : null,
              ),
            ),
    PasswordBoxUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : _withTooltip(
              n.tooltip,
              IcTextBox(
                semanticsId: n.key,
                label: n.label,
                kind: IcTextBoxKind.secret,
                value: n.value,
                placeholder: n.placeholder,
                sealed: n.sealed,
                revealable: n.revealable,
                helper: n.helper,
                error: n.error,
                enabled: n.enabled,
                onSubmitted: n.onSubmit != null
                    ? (v) => onDispatch(n.onSubmit!.withValue(v))
                    : null,
              ),
            ),
    PinInputUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcPinInput(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              length: n.length,
              value: n.value ?? '',
              helper: n.helper,
              error: n.error,
              masked: n.masked,
              onSubmitted: n.enabled && n.onSubmit != null
                  ? (v) => onDispatch(n.onSubmit!.withValue(v))
                  : null,
            ),
    TextAreaUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcTextBox(
              semanticsId: n.key,
              label: n.label,
              kind: IcTextBoxKind.multiline,
              value: n.value,
              placeholder: n.placeholder,
              maxLength: n.maxLength,
              maxLines: n.maxLines,
              helper: n.helper,
              error: n.error,
              enabled: n.enabled,
              onChanged: n.liveChange && n.onSubmit != null
                  ? (v) => onDispatch(n.onSubmit!.withValue(v))
                  : null,
              onSubmitted: n.onSubmit != null
                  ? (v) => onDispatch(n.onSubmit!.withValue(v))
                  : null,
            ),
    NumberBoxUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : _withTooltip(
              n.tooltip,
              IcNumberBox(
                key: n.key.isNotEmpty ? ValueKey(n.key) : null,
                label: n.label,
                value: n.value,
                min: n.min,
                max: n.max,
                step: n.step,
                unit: n.unit,
                onChanged: n.enabled && n.onChange != null
                    ? (v) => onDispatch(n.onChange!.withValue('$v'))
                    : null,
              ),
            ),
    TagInputUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcTagInput(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              label: n.label,
              tags: n.tags,
              placeholder: n.placeholder ?? 'Add tag...',
              onChanged: n.enabled && n.onChange != null
                  ? (tags) => onDispatch(n.onChange!.withValue(tags.join(',')))
                  : null,
            ),
    FileDropZoneUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcFileDropZone(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              prompt: n.prompt,
              acceptHint: n.acceptHint,
              browseLabel: n.browseLabel ?? 'Browse files',
              onBrowse: n.enabled && n.onSelect != null
                  ? () => onDispatch(n.onSelect!)
                  : null,
            ),
    RadioGroupUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcRadioGroup(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              label: n.label,
              selectedId: n.selectedId,
              options: n.options,
              horizontal: n.horizontal,
              onChanged: n.enabled && n.onSelect != null
                  ? (id) => onDispatch(n.onSelect!.withValue(id))
                  : null,
            ),
    SegmentedControlUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcSegmentedControl(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              selectedId: n.selectedId,
              options: n.options,
              onChanged: n.enabled && n.onSelect != null
                  ? (id) => onDispatch(n.onSelect!.withValue(id))
                  : null,
            ),
    RangeSliderUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcRangeSlider(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              label: n.label,
              start: n.start,
              end: n.end,
              min: n.min,
              max: n.max,
              step: n.step,
              prefix: n.prefix,
              unit: n.unit,
              onChanged: n.enabled && n.onChange != null
                  ? (r) => onDispatch(n.onChange!.withValue('${r.$1}:${r.$2}'))
                  : null,
            ),
    DatePickerUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcDatePicker(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              label: n.label,
              valueIso: n.valueIso,
              presets: n.presets ?? const ['Today', 'Tomorrow', 'Next Week'],
              onSelected: n.enabled && n.onSelect != null
                  ? (iso) => onDispatch(n.onSelect!.withValue(iso))
                  : null,
            ),
    TimePickerUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcTimePicker(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              label: n.label,
              value: n.value,
              presets: n.presets ?? const ['09:00', '12:00', '15:00', '18:00'],
              onSelected: n.enabled && n.onSelect != null
                  ? (val) => onDispatch(n.onSelect!.withValue(val))
                  : null,
            ),
    ColorPickerUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcColorPicker(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              label: n.label,
              valueHex: n.valueHex,
              swatches:
                  n.swatches ??
                  const [
                    '#1F5EFF',
                    '#12A150',
                    '#E8A317',
                    '#DC2626',
                    '#A78BFA',
                    '#C2410C',
                  ],
              opacityPercent: n.opacityPercent,
              onSelected: n.enabled && n.onSelect != null
                  ? (hex) => onDispatch(n.onSelect!.withValue(hex))
                  : null,
            ),
    ChatComposerUiNode n =>
      !n.visible
          ? const SizedBox.shrink()
          : IcChatComposer(
              key: n.key.isNotEmpty ? ValueKey(n.key) : null,
              value: n.value,
              placeholder: n.placeholder ?? 'Ask anything…',
              mode: n.mode,
              modelLabel: n.modelLabel,
              brandAsset: n.brandAsset,
              attachments: n.attachments,
              voiceStatus: n.voiceStatus,
              voiceError: n.voiceError,
              voiceActive: n.voiceActive,
              onSubmit: n.enabled && n.onSubmit != null
                  ? (text) => onDispatch(n.onSubmit!.withValue(text))
                  : null,
              onStop: n.enabled && n.onStop != null
                  ? () => onDispatch(n.onStop!)
                  : null,
              onAttach: n.enabled && n.onAttach != null
                  ? () => unawaited(
                      _pickAndDispatchAttachments(n.onAttach!, onDispatch),
                    )
                  : null,
              onRemoveAttachment: n.enabled && n.onRemoveAttachment != null
                  ? (path) => onDispatch(n.onRemoveAttachment!.withValue(path))
                  : null,
              onSelectModel: n.enabled && n.onSelectModel != null
                  ? () => onDispatch(n.onSelectModel!)
                  : null,
              onVoice: n.enabled && n.onVoice != null
                  ? () => onDispatch(n.onVoice!)
                  : null,
              onDismissVoiceError: n.onDismissVoiceError != null
                  ? () => onDispatch(n.onDismissVoiceError!)
                  : null,
              popoverContent: n.popoverContent != null
                  ? child(n.popoverContent!)
                  : null,
              popoverOpen: n.popoverOpen,
              onDismissPopover: n.onDismissPopover != null
                  ? () => onDispatch(n.onDismissPopover!)
                  : null,
              onEditLast: n.enabled && n.onEditLast != null
                  ? () => onDispatch(n.onEditLast!)
                  : null,
              maxWidth: n.maxWidth,
              draftRevision: n.draftRevision,
            ),
    MemoryMeterUiNode n => IcMemoryMeter(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      label: n.label,
      usedGb: n.usedGb,
      totalGb: n.totalGb,
      accent: n.accent,
      subtitle: n.subtitle,
    ),
    DownloadProgressRowUiNode n => IcDownloadProgressRow(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      modelId: n.modelId,
      displayName: n.displayName,
      phase: n.phase,
      bytesReceived: n.bytesReceived,
      totalBytes: n.totalBytes,
      speedBytesPerSec: n.speedBytesPerSec,
      etaSeconds: n.etaSeconds,
      licenseBadge: n.licenseBadge,
      sha256Verified: n.sha256Verified,
      error: n.error,
      onInstall: n.onInstall != null ? () => onDispatch(n.onInstall!) : null,
      onPause: n.onPause != null ? () => onDispatch(n.onPause!) : null,
      onResume: n.onResume != null ? () => onDispatch(n.onResume!) : null,
      onCancel: n.onCancel != null ? () => onDispatch(n.onCancel!) : null,
    ),
  };

  static Widget buildV18({
    required UiV18Node node,
    required UiNodeBuilder child,
    required void Function(UiCommand command) onDispatch,
  }) => switch (node) {
    ProviderModelPickerUiNode n => IcProviderModelPicker(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      providers: [
        for (final p in n.providers)
          IcProviderPickerGroup(
            providerId: '${p['id'] ?? p['providerId'] ?? ''}',
            displayName: '${p['name'] ?? p['displayName'] ?? ''}',
            brandAsset: '${p['brandAsset'] ?? 'intochat'}',
            authMode: p['authMode']?.toString(),
            statusDetail: p['statusDetail']?.toString(),
            isConfigured: p['isReady'] == true || p['isConfigured'] == true,
            models: [
              for (final m
                  in (p['models'] is List
                      ? [
                          for (final item in p['models'] as List)
                            if (item is Map) Map<String, dynamic>.from(item),
                        ]
                      : [
                          for (final item in n.models)
                            if ('${item['providerId'] ?? ''}' ==
                                '${p['id'] ?? p['providerId'] ?? ''}')
                              item,
                        ]))
                IcProviderModelItem(
                  modelId: '${m['modelId'] ?? ''}',
                  displayName: '${m['displayName'] ?? ''}',
                  subtitle: '${m['subtitle'] ?? ''}',
                  isLocal: m['isLocal'] == true,
                  tags: m['tags'] is List
                      ? <String>[for (final t in m['tags'] as List) '$t']
                      : const <String>[],
                  selected:
                      m['selected'] == true ||
                      '${m['modelId'] ?? ''}' == (n.activeModelId ?? ''),
                ),
            ],
          ),
      ],
      selectedProviderId: n.selectedProviderId,
      selectedModelId: n.activeModelId ?? 'auto',
      initialQuery: n.searchQuery,
      onSelectModel: (id) {
        if (n.onSelectModel != null) {
          onDispatch(n.onSelectModel!.withValue(id));
        }
      },
      onManageProviders: n.onManageProviders != null
          ? () => onDispatch(n.onManageProviders!)
          : null,
      onClose: n.onClose != null ? () => onDispatch(n.onClose!) : null,
    ),
    TurnActivityUiNode n => IcTurnActivity(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      thinkingText: n.thinkingText,
      thinkingDurationMs: n.thinkingDurationMs,
      isStreaming: n.streaming,
      steps: [
        for (final s in n.steps)
          IcTurnActivityStep(
            label: '${s['label'] ?? s['name'] ?? ''}',
            status: '${s['status'] ?? 'completed'}',
            argumentsJson: s['argumentsJson']?.toString(),
            outputPreview: (s['outputPreview'] ?? s['summary'])?.toString(),
          ),
      ],
    ),
    ImageGalleryCardUiNode n => IcImageGalleryCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.caption,
      images: [
        for (final img in n.images)
          IcImageGalleryItem(
            uri: '${img['uri'] ?? img['url'] ?? ''}',
            caption: (img['caption'] ?? img['alt'])?.toString(),
            mediaType: img['mediaType']?.toString(),
          ),
      ],
      onOpenLightbox: n.onOpenLightbox != null
          ? (img) => onDispatch(n.onOpenLightbox!.withValue(img.uri))
          : null,
    ),
    VideoCardUiNode n => IcVideoCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      src: n.url ?? '',
      title: n.title,
      durationLabel: n.durationLabel,
      posterUri: n.posterUrl,
      onOpenInFilmCraft: n.onOpenInFilmCraft != null
          ? () => onDispatch(n.onOpenInFilmCraft!)
          : null,
    ),
    EmbeddedAppCardUiNode n => IcInlineAppCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      appId: n.appId,
      title: n.title,
      kind: n.appKind,
      subtitle: n.subtitle,
      documentPath: n.resourceUri,
      embedUrl: n.embedUrl,
      height: n.maxHeight,
      interactiveByDefault: n.interactiveByDefault,
      onExpand: n.onExpand != null ? () => onDispatch(n.onExpand!) : null,
      onPopOut: n.onOpenFull != null ? () => onDispatch(n.onOpenFull!) : null,
      child: n.content != null ? child(n.content!) : null,
    ),
  };

  static Widget _withTooltip(String? tip, Widget child) =>
      tip != null && tip.isNotEmpty
      ? IcHoverHint(message: tip, child: child)
      : child;

  static List<IcMenuItem> _toMenuItems(
    List<MenuItemUiModel> items,
    UiCommand? fallback,
    void Function(UiCommand command) onDispatch,
  ) => [
    for (final it in items)
      IcMenuItem(
        id: it.id,
        label: it.label,
        icon: it.icon,
        shortcut: it.shortcut,
        danger: it.danger,
        dividerBefore: it.dividerBefore,
        disabled: it.disabled,
        submenu: _toMenuItems(it.submenu, fallback, onDispatch),
        onSelected: it.command != null ? () => onDispatch(it.command!) : null,
      ),
  ];
}
