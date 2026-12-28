import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

/// Signature v8.1 AI Provider & Model Selector Popover (FigCraft Page 10 / 07b).
/// Composes the canonical 3x2 [IcProviderTilePopover] with IntoChat Auto first
/// and only user-configured external BYOK providers below.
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
        subtitle: 'LFM3-1.7B Light / Qwen3-14B Hard auto-routing',
      ),
      ChatModelOption(
        modelId: 'intochat/spark',
        displayName: 'IntoChat Spark',
        subtitle: 'Fast local LFM3-1.7B chat & voice',
      ),
      ChatModelOption(
        modelId: 'intochat/deep',
        displayName: 'IntoChat Deep',
        subtitle: 'Qwen3-14B reasoning, coding & tools',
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

    final tiles = <IcProviderTileItem>[
      for (final m in intoChat.models)
        IcProviderTileItem(
          id: m.modelId.toLowerCase() == 'intochat/auto' ? 'auto' : m.modelId,
          name: m.displayName,
          subtitle: m.subtitle,
          brandAsset: intoChat.brandAsset,
          isIntoChat: true,
          selected:
              selected == m.modelId.toLowerCase() ||
              (selected == 'auto' &&
                  m.modelId.toLowerCase() == 'intochat/auto'),
        ),
      for (final p in extraConfigured)
        for (final m in p.models)
          IcProviderTileItem(
            id: m.modelId,
            name: m.displayName,
            subtitle: '${p.displayName} · ${m.subtitle}',
            brandAsset: p.brandAsset,
            selected: selected == m.modelId.toLowerCase(),
          ),
    ];

    final anyReady = intoChat.isConfigured || extraConfigured.isNotEmpty;
    final routeLabel = router.activeRouteSummary.trim().isNotEmpty
        ? router.activeRouteSummary.trim()
        : 'IntoChat AI';

    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 540, maxHeight: 460),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          IcProviderTilePopover(
            providers: tiles,
            onSelect: onSelectModel,
            footer: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p8,
              children: [
                Row(
                  spacing: t.space.p8,
                  children: [
                    const IcBrandIcon(
                      assetId: 'assets/icons/svg/intochat.svg',
                      size: 16,
                    ),
                    Expanded(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text('IntoChat AI', style: t.type.captionStrong),
                          if (router.activeRouteSummary.trim().isNotEmpty)
                            Text(
                              routeLabel,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: t.type.caption,
                            ),
                        ],
                      ),
                    ),
                    IcBadge(
                      label: anyReady ? 'Active' : 'Setup',
                      tone: anyReady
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
                if (!anyReady)
                  IcButton(
                    semanticsId: 'chat/router:setup-intochat',
                    label: 'Connect IntoChat Key in Settings…',
                    icon: 'key-round',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.primary,
                    onPressed: onConfigureProviders,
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
          ),
        ],
      ),
    );
  }
}
