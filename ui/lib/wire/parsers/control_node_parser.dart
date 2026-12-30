import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_chat_composer.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';
import 'package:intochat_os_flutter_shell/wire/parsers/ui_node_parser.dart';

abstract final class UiV8NodeParser {
  static UiNode? tryParse(String kind, Map<String, dynamic> json) =>
      switch (kind) {
        'toggleButton' => ToggleButtonUiNode(
          key: _str(json['key']),
          label: _str(json['label']),
          isPressed: json['isPressed'] == true,
          icon: _strOrNull(json['icon']),
          onToggle: UiCommand.fromJson(json['onToggle']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
          tooltip: _strOrNull(json['tooltip']),
          size: parseControlSize(json['size']),
        ),
        'splitButton' => SplitButtonUiNode(
          key: _str(json['key']),
          label: _str(json['label']),
          tone: parseButtonKind(json['variant'] ?? json['buttonKind']),
          icon: _strOrNull(json['icon']),
          items: _menuItems(json['items']),
          command: UiCommand.fromJson(json['command']),
          onSelectItem: UiCommand.fromJson(json['onSelectItem']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
          tooltip: _strOrNull(json['tooltip']),
          size: parseControlSize(json['size']),
          loading: json['loading'] == true,
        ),
        'dropDownButton' => DropDownButtonUiNode(
          key: _str(json['key']),
          label: _str(json['label']),
          tone: parseButtonKind(json['variant'] ?? json['buttonKind']),
          icon: _strOrNull(json['icon']),
          items: _menuItems(json['items']),
          onSelectItem: UiCommand.fromJson(json['onSelectItem']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
          tooltip: _strOrNull(json['tooltip']),
          size: parseControlSize(json['size']),
        ),
        'buttonGroup' => ButtonGroupUiNode(
          key: _str(json['key']),
          items: [
            for (final it in _list(json['items']))
              if (it is Map)
                ButtonGroupItemUiModel(
                  id: _str(it['id']),
                  label: _str(it['label']),
                  icon: _strOrNull(it['icon']),
                  disabled: it['disabled'] == true,
                ),
          ],
          selectedId: _strOrNull(json['selectedId']),
          onSelect: UiCommand.fromJson(json['onSelect']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
          tooltip: _strOrNull(json['tooltip']),
          size: parseControlSize(json['size']),
        ),
        'menuFlyout' => MenuFlyoutUiNode(
          key: _str(json['key']),
          items: _menuItems(json['items']),
          onSelect: UiCommand.fromJson(json['onSelect']),
          open: json['open'] != false,
        ),
        'searchBox' => SearchBoxUiNode(
          key: _str(json['key']),
          value: _strOrNull(json['value']),
          placeholder: _strOrNull(json['placeholder']),
          shortcutHint: _strOrNull(json['shortcutHint']),
          liveChange: json['liveChange'] == true,
          onSubmit: UiCommand.fromJson(json['onSubmit']),
          onChange: UiCommand.fromJson(json['onChange']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
          tooltip: _strOrNull(json['tooltip']),
          autofocus: json['autoFocus'] == true,
        ),
        'passwordBox' => PasswordBoxUiNode(
          key: _str(json['key']),
          label: _str(json['label']),
          value: _strOrNull(json['value']),
          placeholder: _strOrNull(json['placeholder']),
          sealed: json['sealed'] == true,
          revealable: json['revealable'] != false,
          helper: _strOrNull(json['helper']),
          error: _strOrNull(json['error']),
          onSubmit: UiCommand.fromJson(json['onSubmit']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
          tooltip: _strOrNull(json['tooltip']),
        ),
        'pinInput' => PinInputUiNode(
          key: _str(json['key']),
          length: _int(json['length'], 6),
          value: _strOrNull(json['value']),
          helper: _strOrNull(json['helper']),
          error: _strOrNull(json['error']),
          masked: json['masked'] == true,
          onSubmit: UiCommand.fromJson(json['onSubmit']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'textArea' => TextAreaUiNode(
          key: _str(json['key']),
          label: _str(json['label']),
          value: _strOrNull(json['value']),
          placeholder: _strOrNull(json['placeholder']),
          maxLength: _intOrNull(json['maxLength']),
          maxLines: _intOrNull(json['maxLines']),
          helper: _strOrNull(json['helper']),
          error: _strOrNull(json['error']),
          liveChange: json['liveChange'] == true,
          onSubmit: UiCommand.fromJson(json['onSubmit']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'numberBox' => NumberBoxUiNode(
          key: _str(json['key']),
          label: _strOrNull(json['label']),
          value: json['value'] is num ? json['value'] as num : 0,
          min: json['min'] is num ? json['min'] as num : null,
          max: json['max'] is num ? json['max'] as num : null,
          step: json['step'] is num ? json['step'] as num : 1,
          unit: _strOrNull(json['unit']),
          onChange: UiCommand.fromJson(json['onChange']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
          tooltip: _strOrNull(json['tooltip']),
        ),
        'tagInput' => TagInputUiNode(
          key: _str(json['key']),
          label: _strOrNull(json['label']),
          tags: [for (final t in _list(json['tags'])) '$t'],
          placeholder: _strOrNull(json['placeholder']),
          onChange: UiCommand.fromJson(json['onChange']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'fileDropZone' => FileDropZoneUiNode(
          key: _str(json['key']),
          prompt: _str(json['prompt']),
          acceptHint: _strOrNull(json['acceptHint']),
          browseLabel: _strOrNull(json['browseLabel']),
          onSelect: UiCommand.fromJson(json['onSelect']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'radioGroup' => RadioGroupUiNode(
          key: _str(json['key']),
          label: _strOrNull(json['label']),
          selectedId: _strOrNull(json['selectedId']),
          options: _options(json['options']),
          horizontal: json['horizontal'] == true,
          onSelect: UiCommand.fromJson(json['onSelect']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'segmentedControl' => SegmentedControlUiNode(
          key: _str(json['key']),
          selectedId: _strOrNull(json['selectedId']),
          options: _options(json['options']),
          onSelect: UiCommand.fromJson(json['onSelect']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
          size: parseControlSize(json['size']),
        ),
        'rangeSlider' => RangeSliderUiNode(
          key: _str(json['key']),
          label: _strOrNull(json['label']),
          start: _num(json['start'], 0),
          end: _num(json['end'], 100),
          min: _num(json['min'], 0),
          max: _num(json['max'], 100),
          step: _num(json['step'], 1),
          prefix: _strOrNull(json['prefix']),
          unit: _strOrNull(json['unit']),
          onChange: UiCommand.fromJson(json['onChange']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'datePicker' => DatePickerUiNode(
          key: _str(json['key']),
          label: _strOrNull(json['label']),
          valueIso: _strOrNull(json['valueIso']),
          presets: _stringsOrNull(json['presets']),
          onSelect: UiCommand.fromJson(json['onSelect']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'timePicker' => TimePickerUiNode(
          key: _str(json['key']),
          label: _strOrNull(json['label']),
          value: _strOrNull(json['value']),
          presets: _stringsOrNull(json['presets']),
          onSelect: UiCommand.fromJson(json['onSelect']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'colorPicker' => ColorPickerUiNode(
          key: _str(json['key']),
          label: _strOrNull(json['label']),
          valueHex: _strOrNull(json['valueHex']),
          swatches: _stringsOrNull(json['swatches']),
          opacityPercent: _int(json['opacityPercent'], 100),
          onSelect: UiCommand.fromJson(json['onSelect']),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'chatComposer' => ChatComposerUiNode(
          key: _str(json['key']),
          value: _strOrNull(json['value']),
          placeholder: _strOrNull(json['placeholder']),
          mode: _parseComposerMode(json['mode']),
          modelLabel: _strOrNull(json['modelLabel']),
          brandAsset: _strOrNull(json['brandAsset']),
          attachments: [for (final a in _list(json['attachments'])) '$a'],
          voiceStatus: _strOrNull(json['voiceStatus']),
          voiceError: _strOrNull(json['voiceError']),
          voiceActive: json['voiceActive'] == true,
          onSubmit: UiCommand.fromJson(json['onSubmit']),
          onStop: UiCommand.fromJson(json['onStop']),
          onAttach: UiCommand.fromJson(json['onAttach']),
          onRemoveAttachment: UiCommand.fromJson(json['onRemoveAttachment']),
          onSelectModel: UiCommand.fromJson(json['onSelectModel']),
          onVoice: UiCommand.fromJson(json['onVoice']),
          onDismissVoiceError: UiCommand.fromJson(json['onDismissVoiceError']),
          popoverContent: json['popoverContent'] is Map
              ? UiNode.parse(
                  Map<String, dynamic>.from(json['popoverContent'] as Map),
                )
              : null,
          popoverOpen: json['popoverOpen'] == true,
          onDismissPopover: UiCommand.fromJson(json['onDismissPopover']),
          onEditLast: UiCommand.fromJson(json['onEditLast']),
          maxWidth: json['maxWidth'] is num
              ? (json['maxWidth'] as num).toDouble()
              : 760,
          draftRevision: _int(json['draftRevision'], 0),
          enabled: json['enabled'] != false,
          visible: json['visible'] != false,
        ),
        'memoryMeter' => MemoryMeterUiNode(
          key: _str(json['key']),
          label: _str(json['label']),
          usedGb: _num(json['usedGb'], 0),
          totalGb: _num(json['totalGb'], 1),
          accent: _str(json['accent'], 'primary'),
          subtitle: _strOrNull(json['subtitle']),
        ),
        'downloadProgressRow' => DownloadProgressRowUiNode(
          key: _str(json['key']),
          modelId: _str(json['modelId']),
          displayName: _str(json['displayName']),
          phase: _str(json['phase'], 'Queued'),
          bytesReceived: _int(json['bytesReceived'], 0),
          totalBytes: _int(json['totalBytes'], 0),
          speedBytesPerSec: _int(json['speedBytesPerSec'], 0),
          etaSeconds: _intOrNull(json['etaSeconds']),
          licenseBadge: _strOrNull(json['licenseBadge']),
          sha256Verified: json['sha256Verified'] == true,
          error: _strOrNull(json['error']),
          onInstall: UiCommand.fromJson(json['onInstall']),
          onPause: UiCommand.fromJson(json['onPause']),
          onResume: UiCommand.fromJson(json['onResume']),
          onCancel: UiCommand.fromJson(json['onCancel']),
        ),
        'providerModelPicker' => ProviderModelPickerUiNode(
          key: _str(json['key']),
          providers: _maps(json['providers']),
          models: _maps(json['models']),
          selectedProviderId: _strOrNull(json['selectedProviderId']),
          activeModelId: _strOrNull(
            json['selectedModelId'] ?? json['activeModelId'],
          ),
          searchQuery: _strOrNull(json['searchQuery']),
          onSelectModel: UiCommand.fromJson(json['onSelectModel']),
          onManageProviders: UiCommand.fromJson(json['onManageProviders']),
          onClose: UiCommand.fromJson(json['onClose']),
        ),
        'turnActivity' => TurnActivityUiNode(
          key: _str(json['key']),
          thinkingText: _strOrNull(json['thinkingText']),
          thinkingDurationMs: _intOrNull(json['thinkingDurationMs']),
          steps: _maps(json['steps']),
          streaming: json['isStreaming'] == true || json['streaming'] == true,
        ),
        'imageGalleryCard' => ImageGalleryCardUiNode(
          key: _str(json['key']),
          images: _maps(json['images']),
          caption: _strOrNull(json['title'] ?? json['caption']),
          onOpenLightbox: UiCommand.fromJson(json['onOpenLightbox']),
        ),
        'videoCard' => VideoCardUiNode(
          key: _str(json['key']),
          title: _str(json['title']),
          url: _strOrNull(json['src'] ?? json['url']),
          durationLabel: _strOrNull(json['durationLabel']),
          posterUrl: _strOrNull(json['posterUri'] ?? json['posterUrl']),
          onOpenInFilmCraft: UiCommand.fromJson(json['onOpenInFilmCraft']),
        ),
        'embeddedAppCard' => EmbeddedAppCardUiNode(
          key: _str(json['key']),
          appId: _str(json['appId']),
          title: _str(json['title']),
          appKind: _str(json['appKind'], 'artcraft'),
          subtitle: _strOrNull(json['subtitle']),
          resourceUri: _strOrNull(json['documentPath'] ?? json['resourceUri']),
          embedUrl: _strOrNull(json['embedUrl']),
          maxHeight: _num(json['height'] ?? json['maxHeight'], 400),
          interactiveByDefault: json['interactiveByDefault'] != false,
          onExpand: UiCommand.fromJson(json['onExpand']),
          onOpenFull: UiCommand.fromJson(json['onOpenFull']),
          content: json['content'] is Map
              ? UiNodeParser.parse(
                  Map<String, dynamic>.from(json['content'] as Map),
                )
              : null,
        ),
        _ => null,
      };

  static IcControlSize parseControlSize(Object? raw) =>
      switch ('$raw'.toLowerCase()) {
        'sm' || 'small' => IcControlSize.sm,
        'lg' || 'large' => IcControlSize.lg,
        _ => IcControlSize.md,
      };

  static IcButtonTone parseButtonKind(Object? raw) =>
      switch ('$raw'.toLowerCase()) {
        'primary' => IcButtonTone.primary,
        'soft' => IcButtonTone.soft,
        'ghost' => IcButtonTone.ghost,
        'destructive' || 'danger' => IcButtonTone.danger,
        'dangerprimary' => IcButtonTone.dangerPrimary,
        'link' => IcButtonTone.link,
        _ => IcButtonTone.secondary,
      };
}

List<MenuItemUiModel> _menuItems(Object? raw) => [
  for (final item in _list(raw))
    if (item is Map)
      MenuItemUiModel(
        id: _str(item['id']),
        label: _str(item['label']),
        icon: _strOrNull(item['icon']),
        shortcut: _strOrNull(item['shortcut']),
        danger: item['danger'] == true,
        dividerBefore: item['dividerBefore'] == true,
        disabled: item['disabled'] == true,
        submenu: _menuItems(item['submenu']),
        command: UiCommand.fromJson(item['command']),
      ),
];

List<IcSelectOption> _options(Object? raw) => [
  for (final o in _list(raw))
    if (o is Map) IcSelectOption(id: _str(o['id']), label: _str(o['label'])),
];

IcChatComposerMode _parseComposerMode(Object? raw) =>
    switch ('$raw'.toLowerCase()) {
      'focused' => IcChatComposerMode.focused,
      'streaming' => IcChatComposerMode.streaming,
      _ => IcChatComposerMode.idle,
    };

List<Object?> _list(Object? v) => v is List ? v : const [];
List<Map<String, dynamic>> _maps(Object? v) => [
  for (final item in _list(v))
    if (item is Map) Map<String, dynamic>.from(item),
];
List<String>? _stringsOrNull(Object? v) =>
    v is List ? [for (final s in v) '$s'] : null;
String _str(Object? v, [String fallback = '']) => v?.toString() ?? fallback;
String? _strOrNull(Object? v) => v?.toString();
double _num(Object? v, double fallback) => v is num ? v.toDouble() : fallback;
int _int(Object? v, int fallback) => v is num ? v.toInt() : fallback;
int? _intOrNull(Object? v) => v is num ? v.toInt() : null;
