import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcProviderModelItem {
  const IcProviderModelItem({
    required this.modelId,
    required this.displayName,
    required this.subtitle,
    this.selected = false,
    this.isLocal = false,
    this.tags = const [],
  });

  final String modelId, displayName, subtitle;
  final bool selected, isLocal;
  final List<String> tags;
}

@immutable
final class IcProviderPickerGroup {
  const IcProviderPickerGroup({
    required this.providerId,
    required this.displayName,
    required this.brandAsset,
    required this.isConfigured,
    this.authMode,
    this.statusDetail,
    this.models = const [],
  });

  final String providerId, displayName, brandAsset;
  final bool isConfigured;
  final String? authMode, statusDetail;
  final List<IcProviderModelItem> models;
}

final class IcProviderModelPicker extends StatefulWidget {
  const IcProviderModelPicker({
    super.key,
    required this.providers,
    required this.selectedModelId,
    this.selectedProviderId,
    this.initialQuery,
    this.onSelectModel,
    this.onManageProviders,
    this.onClose,
  });

  final List<IcProviderPickerGroup> providers;
  final String selectedModelId;
  final String? selectedProviderId;
  final String? initialQuery;
  final ValueChanged<String>? onSelectModel;
  final VoidCallback? onManageProviders;
  final VoidCallback? onClose;

  @override
  State<IcProviderModelPicker> createState() => _IcProviderModelPickerState();
}

final class _IcProviderModelPickerState extends State<IcProviderModelPicker> {
  late String _selectedProviderId;
  String _query = '';

  @override
  void initState() {
    super.initState();
    _query = widget.initialQuery ?? '';
    _selectedProviderId =
        widget.selectedProviderId ??
        (widget.providers.isNotEmpty
            ? widget.providers.first.providerId
            : 'intochat');
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final q = _query.trim().toLowerCase();
    final activeGroup =
        widget.providers
            .where((p) => p.providerId == _selectedProviderId)
            .firstOrNull ??
        (widget.providers.isNotEmpty ? widget.providers.first : null);

    final visibleModels = <(IcProviderPickerGroup, IcProviderModelItem)>[];
    if (q.isNotEmpty) {
      for (final p in widget.providers) {
        for (final m in p.models) {
          if (m.displayName.toLowerCase().contains(q) ||
              m.modelId.toLowerCase().contains(q) ||
              p.displayName.toLowerCase().contains(q)) {
            visibleModels.add((p, m));
          }
        }
      }
    } else if (activeGroup != null) {
      for (final m in activeGroup.models) {
        visibleModels.add((activeGroup, m));
      }
    }

    return LayoutBuilder(
      builder: (_, constraints) {
        final targetW = constraints.maxWidth.isFinite
            ? math.min(620.0, constraints.maxWidth)
            : 620.0;
        final isUnconfiguredSelected =
            q.isEmpty && activeGroup != null && !activeGroup.isConfigured;

        return Container(
          width: targetW,
          height: 368,
          padding: EdgeInsets.all(t.space.p12),
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.border),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: t.space.p10,
            children: [
              Row(
                spacing: t.space.p8,
                children: [
                  Expanded(
                    child: IcTextBox(
                      semanticsId: 'picker:model-search',
                      kind: IcTextBoxKind.search,
                      value: _query,
                      placeholder: 'Search models or providers…',
                      onChanged: (v) => setState(() => _query = v),
                    ),
                  ),
                  if (widget.onClose != null)
                    IcIconButton(
                      icon: 'x',
                      tooltip: 'Close',
                      size: 28,
                      onPressed: widget.onClose,
                    ),
                ],
              ),
              Expanded(
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: t.space.p10,
                  children: [
                    SizedBox(
                      width: 204,
                      child: Container(
                        padding: EdgeInsets.all(t.space.p6),
                        decoration: BoxDecoration(
                          color: t.colors.recessed,
                          borderRadius: BorderRadius.circular(t.radii.button),
                          border: Border.all(color: t.colors.border),
                        ),
                        child: ListView(
                          children: [
                            for (final p in widget.providers)
                              NakedButton(
                                onPressed: () => setState(
                                  () => _selectedProviderId = p.providerId,
                                ),
                                builder: (_, state, _) {
                                  final selected =
                                      p.providerId == _selectedProviderId;
                                  return Container(
                                    margin: const EdgeInsets.only(bottom: 4),
                                    padding: EdgeInsets.symmetric(
                                      horizontal: t.space.p8,
                                      vertical: t.space.p8,
                                    ),
                                    decoration: BoxDecoration(
                                      color: selected
                                          ? t.colors.accentSoft
                                          : state.isHovered
                                          ? t.colors.overlayHover
                                          : const Color(0x00000000),
                                      borderRadius: BorderRadius.circular(
                                        t.radii.sm,
                                      ),
                                    ),
                                    child: Row(
                                      spacing: t.space.p8,
                                      children: [
                                        IcBrandIcon(
                                          assetId: p.brandAsset,
                                          size: 16,
                                        ),
                                        Expanded(
                                          child: Column(
                                            crossAxisAlignment:
                                                CrossAxisAlignment.start,
                                            children: [
                                              Text(
                                                p.displayName,
                                                maxLines: 1,
                                                overflow: TextOverflow.ellipsis,
                                                style: t.type.captionStrong
                                                    .copyWith(
                                                      color: selected
                                                          ? t.colors.accent
                                                          : p.isConfigured
                                                          ? t.colors.ink
                                                          : t.colors.inkMuted,
                                                    ),
                                              ),
                                              if (p.statusDetail != null &&
                                                  p.statusDetail!.isNotEmpty)
                                                Text(
                                                  p.statusDetail!,
                                                  maxLines: 1,
                                                  overflow:
                                                      TextOverflow.ellipsis,
                                                  style: t.type.caption
                                                      .copyWith(
                                                        fontSize: 10.5,
                                                        color:
                                                            t.colors.inkMuted,
                                                      ),
                                                ),
                                            ],
                                          ),
                                        ),
                                        if (p.isConfigured)
                                          IcIcon(
                                            name: 'check',
                                            size: 12,
                                            color: selected
                                                ? t.colors.accent
                                                : t.colors.done,
                                          ),
                                      ],
                                    ),
                                  );
                                },
                              ),
                          ],
                        ),
                      ),
                    ),
                    Expanded(
                      child: isUnconfiguredSelected
                          ? Container(
                              padding: EdgeInsets.all(t.space.p16),
                              decoration: BoxDecoration(
                                color: t.colors.recessed,
                                borderRadius: BorderRadius.circular(
                                  t.radii.button,
                                ),
                                border: Border.all(color: t.colors.border),
                              ),
                              child: Column(
                                mainAxisAlignment: MainAxisAlignment.center,
                                crossAxisAlignment: CrossAxisAlignment.start,
                                spacing: t.space.p8,
                                children: [
                                  Row(
                                    spacing: t.space.p8,
                                    children: [
                                      IcBrandIcon(
                                        assetId: activeGroup.brandAsset,
                                        size: 20,
                                      ),
                                      Text(
                                        'Connect ${activeGroup.displayName}',
                                        style: t.type.bodyStrong,
                                      ),
                                    ],
                                  ),
                                  Text(
                                    'Add your ${activeGroup.displayName} API key in Settings to use these models. Keys are encrypted in PIN-Vault.',
                                    style: t.type.caption.copyWith(
                                      color: t.colors.inkMuted,
                                    ),
                                  ),
                                  if (widget.onManageProviders != null)
                                    Padding(
                                      padding: EdgeInsets.only(top: t.space.p4),
                                      child: IcButton(
                                        semanticsId:
                                            'picker:connect:${activeGroup.providerId}',
                                        label: 'Connect in Settings',
                                        icon: 'sliders',
                                        size: IcControlSize.sm,
                                        tone: IcButtonTone.primary,
                                        onPressed: widget.onManageProviders,
                                      ),
                                    ),
                                ],
                              ),
                            )
                          : ListView(
                              children: [
                                if (visibleModels.isEmpty)
                                  Padding(
                                    padding: EdgeInsets.all(t.space.p16),
                                    child: Text(
                                      'No matching models.',
                                      style: t.type.caption.copyWith(
                                        color: t.colors.inkMuted,
                                      ),
                                    ),
                                  ),
                                for (final (group, m) in visibleModels)
                                  NakedButton(
                                    onPressed:
                                        group.isConfigured &&
                                            widget.onSelectModel != null
                                        ? () => widget.onSelectModel!(m.modelId)
                                        : widget.onManageProviders,
                                    builder: (_, state, _) {
                                      final isSelected =
                                          m.selected ||
                                          m.modelId.toLowerCase() ==
                                              widget.selectedModelId
                                                  .toLowerCase();
                                      return Container(
                                        margin: const EdgeInsets.only(
                                          bottom: 6,
                                        ),
                                        padding: EdgeInsets.symmetric(
                                          horizontal: t.space.p12,
                                          vertical: t.space.p10,
                                        ),
                                        decoration: BoxDecoration(
                                          color: isSelected
                                              ? t.colors.accentSoft
                                              : state.isHovered
                                              ? t.colors.overlayHover
                                              : t.colors.recessed,
                                          borderRadius: BorderRadius.circular(
                                            t.radii.button,
                                          ),
                                          border: Border.all(
                                            color: isSelected
                                                ? t.colors.accent
                                                : t.colors.border,
                                          ),
                                        ),
                                        child: Row(
                                          spacing: t.space.p8,
                                          children: [
                                            Expanded(
                                              child: Column(
                                                crossAxisAlignment:
                                                    CrossAxisAlignment.start,
                                                spacing: 2,
                                                children: [
                                                  Text(
                                                    m.displayName,
                                                    maxLines: 1,
                                                    overflow:
                                                        TextOverflow.ellipsis,
                                                    style: t.type.bodyStrong
                                                        .copyWith(fontSize: 13),
                                                  ),
                                                  Text(
                                                    q.isNotEmpty
                                                        ? '${group.displayName} · ${m.subtitle}'
                                                        : m.subtitle,
                                                    maxLines: 1,
                                                    overflow:
                                                        TextOverflow.ellipsis,
                                                    style: t.type.caption
                                                        .copyWith(
                                                          color:
                                                              t.colors.inkMuted,
                                                        ),
                                                  ),
                                                ],
                                              ),
                                            ),
                                            for (final tag in m.tags.take(2))
                                              IcBadge(
                                                label: tag,
                                                tone: IcStatusTone.neutral,
                                              ),
                                            if (isSelected)
                                              IcIcon(
                                                name: 'check',
                                                size: 14,
                                                color: t.colors.accent,
                                              ),
                                          ],
                                        ),
                                      );
                                    },
                                  ),
                              ],
                            ),
                    ),
                  ],
                ),
              ),
              if (widget.onManageProviders != null)
                Container(
                  padding: EdgeInsets.only(top: t.space.p8),
                  decoration: BoxDecoration(
                    border: Border(top: BorderSide(color: t.colors.border)),
                  ),
                  child: Row(
                    children: [
                      Expanded(
                        child: Text(
                          'Local models run privately by default',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: t.type.caption.copyWith(
                            color: t.colors.inkMuted,
                          ),
                        ),
                      ),
                      IcButton(
                        semanticsId: 'chat/router:manage-providers',
                        label: 'Manage AI Providers…',
                        icon: 'sliders',
                        size: IcControlSize.sm,
                        tone: IcButtonTone.secondary,
                        onPressed: widget.onManageProviders,
                      ),
                    ],
                  ),
                ),
            ],
          ),
        );
      },
    );
  }
}
