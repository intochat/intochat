import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';

/// v1.8 AI Provider & Model Selector Popover (FigCraft Page 10 / 07b).
/// Uses the split master-detail [IcProviderModelPicker] with provider buckets on
/// the left and searchable models on the right.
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
        tags: ['Auto'],
      ),
      ChatModelOption(
        modelId: 'intochat/spark',
        displayName: 'IntoChat Spark',
        subtitle: 'Fast local LFM3-1.7B chat & voice',
        tags: ['Fast', 'Local'],
      ),
      ChatModelOption(
        modelId: 'intochat/deep',
        displayName: 'IntoChat Deep',
        subtitle: 'Qwen3-14B reasoning, coding & tools',
        tags: ['Reasoning', 'Tools'],
      ),
    ],
  );

  @override
  Widget build(BuildContext context) {
    final hasIntoChat = router.providers.any(
      (p) => p.providerId.toLowerCase() == 'intochat',
    );
    final providers = <ChatProviderStatus>[
      if (!hasIntoChat) _defaultIntoChat,
      ...router.providers,
    ];
    final selectedLower = router.selectedModelId.trim().toLowerCase();

    final groups = <IcProviderPickerGroup>[
      for (final p in providers)
        IcProviderPickerGroup(
          providerId: p.providerId,
          displayName: p.displayName,
          brandAsset: p.brandAsset,
          isConfigured: p.isConfigured,
          authMode: p.authMode,
          statusDetail: p.statusDetail,
          models: [
            for (final m in p.models)
              IcProviderModelItem(
                modelId: m.modelId.toLowerCase() == 'intochat/auto'
                    ? 'auto'
                    : m.modelId,
                displayName: m.displayName,
                subtitle: m.subtitle,
                isLocal: m.isLocal,
                tags: m.tags,
                selected:
                    selectedLower == m.modelId.toLowerCase() ||
                    (selectedLower == 'auto' &&
                        m.modelId.toLowerCase() == 'intochat/auto'),
              ),
          ],
        ),
    ];

    return IcProviderModelPicker(
      providers: groups,
      selectedModelId: router.selectedModelId,
      onSelectModel: onSelectModel,
      onManageProviders: onConfigureProviders,
      onClose: onClose,
    );
  }
}
