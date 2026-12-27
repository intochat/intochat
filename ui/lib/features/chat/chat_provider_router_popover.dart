import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';

/// Clean Model & Provider Selector Popover.
/// Shows IntoChat first-party inference at top, followed ONLY by user-configured
/// external providers (zero dead gray mystery icon clutter).
final class ChatProviderRouterPopover extends StatelessWidget {
  const ChatProviderRouterPopover({
    super.key,
    required this.router,
    required this.onSelectModel,
    required this.onConfigureProviders,
    required this.onClose,
  });

  final ChatProviderRouterSnapshot router;
  final ValueChanged<String> onSelectModel;
  final VoidCallback onConfigureProviders;
  final VoidCallback onClose;

  static const _defaultIntoChat = ChatProviderStatus(
    providerId: 'intochat',
    displayName: 'IntoChat',
    brandAsset: 'assets/icons/svg/intochat.svg',
    isConfigured: true,
    isLocal: false,
    models: [
      ChatModelOption(
        modelId: 'intochat/auto',
        displayName: 'IntoChat Auto',
        subtitle: 'Automatic fast & deep routing',
      ),
      ChatModelOption(
        modelId: 'intochat/spark',
        displayName: 'IntoChat Spark',
        subtitle: 'Fast everyday chat & voice',
      ),
      ChatModelOption(
        modelId: 'intochat/deep',
        displayName: 'IntoChat Deep',
        subtitle: 'Deep reasoning, coding & tools',
      ),
    ],
  );

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final intoChat =
        router.providers
            .where((p) => p.providerId.toLowerCase() == 'intochat')
            .firstOrNull ??
        _defaultIntoChat;
    final extraConfigured = router.providers
        .where(
          (p) => p.providerId.toLowerCase() != 'intochat' && p.isConfigured,
        )
        .toList();
    final selected = router.selectedModelId.trim().toLowerCase();

    return Container(
      width: 396,
      constraints: const BoxConstraints(maxHeight: 440),
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surfaceElevated,
        borderRadius: BorderRadius.circular(t.radii.cardV81),
        border: Border.all(color: t.colors.borderStrong),
        boxShadow: t.elevation.xl,
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p10,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              const IcBrandIcon(
                assetId: 'assets/icons/svg/intochat.svg',
                size: 18,
              ),
              Expanded(child: Text('IntoChat AI', style: t.type.controlLabel)),
              IcBadge(
                label: intoChat.isConfigured ? 'Default' : 'Setup',
                tone: intoChat.isConfigured
                    ? IcStatusTone.done
                    : IcStatusTone.thinking,
              ),
              IcIconButton(
                icon: 'x',
                tooltip: 'Close',
                size: 24,
                onPressed: onClose,
              ),
            ],
          ),
          Flexible(
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                spacing: t.space.p8,
                children: [
                  for (final m in intoChat.models)
                    _ModelRow(
                      model: m,
                      brandAsset: intoChat.brandAsset,
                      selected:
                          selected == m.modelId.toLowerCase() ||
                          (selected == 'auto' &&
                              m.modelId.toLowerCase() == 'intochat/auto'),
                      onSelect: () => onSelectModel(
                        m.modelId.toLowerCase() == 'intochat/auto'
                            ? 'auto'
                            : m.modelId,
                      ),
                    ),
                  if (!intoChat.isConfigured)
                    IcButton(
                      semanticsId: 'chat/router:setup-intochat',
                      label: 'Connect IntoChat Key in Settings…',
                      icon: 'key-round',
                      size: IcControlSize.sm,
                      tone: IcButtonTone.primary,
                      onPressed: onConfigureProviders,
                    ),
                  if (extraConfigured.isNotEmpty) ...[
                    Text('CONNECTED PROVIDERS', style: t.type.caption),
                    for (final p in extraConfigured) ...[
                      Row(
                        spacing: t.space.p6,
                        children: [
                          IcBrandIcon(assetId: p.brandAsset, size: 16),
                          Text(p.displayName, style: t.type.caption),
                        ],
                      ),
                      for (final m in p.models)
                        _ModelRow(
                          model: m,
                          brandAsset: p.brandAsset,
                          selected: selected == m.modelId.toLowerCase(),
                          onSelect: () => onSelectModel(m.modelId),
                        ),
                    ],
                  ],
                ],
              ),
            ),
          ),
          IcButton(
            semanticsId: 'chat/router:manage-providers',
            label: 'Manage AI Providers…',
            icon: 'sliders',
            size: IcControlSize.sm,
            tone: IcButtonTone.secondary,
            onPressed: onConfigureProviders,
          ),
        ],
      ),
    );
  }
}

final class _ModelRow extends StatelessWidget {
  const _ModelRow({
    required this.model,
    required this.brandAsset,
    required this.selected,
    required this.onSelect,
  });

  final ChatModelOption model;
  final String brandAsset;
  final bool selected;
  final VoidCallback onSelect;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      semanticLabel: 'chat/model:${model.modelId}',
      onPressed: onSelect,
      builder: (_, state, _) => Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p10,
          vertical: t.space.p8,
        ),
        decoration: BoxDecoration(
          color: selected
              ? t.colors.accent.withValues(alpha: 0.14)
              : state.isHovered
              ? t.colors.recessed
              : const Color(0x00000000),
          borderRadius: BorderRadius.circular(t.radii.button),
          border: Border.all(
            color: selected ? t.colors.accent : t.colors.border,
          ),
        ),
        child: Row(
          spacing: t.space.p8,
          children: [
            Container(
              width: 28,
              height: 28,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: t.colors.contrastWell,
                borderRadius: BorderRadius.circular(t.radii.md),
                border: Border.all(color: t.colors.border),
              ),
              child: IcBrandIcon(assetId: brandAsset, size: 18),
            ),
            Expanded(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(model.displayName, style: t.type.controlLabel),
                  Text(model.subtitle, style: t.type.caption),
                ],
              ),
            ),
            if (selected)
              IcIcon(name: 'check', size: 14, color: t.colors.accent),
          ],
        ),
      ),
    );
  }
}
