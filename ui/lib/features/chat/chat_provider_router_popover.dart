import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../core/design/ic_icon.dart';
import '../../core/design/ic_palette.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_v5_cards.dart';
import 'chat_models.dart';

/// FigCraft UI v5 Page 10 Model & Provider Router Popover (Comment #2).
/// Configured providers appear first at full color; unconfigured appear gray/disabled at the end.
final class ChatProviderRouterPopover extends StatefulWidget {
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

  @override
  State<ChatProviderRouterPopover> createState() =>
      _ChatProviderRouterPopoverState();
}

final class _ChatProviderRouterPopoverState
    extends State<ChatProviderRouterPopover> {
  String? _focusedProviderId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final providers = widget.router.providers;
    final configured = providers.where((p) => p.isConfigured).toList();
    final activeProvider = configured.firstWhere(
      (p) => p.providerId == _focusedProviderId,
      orElse: () => configured.isNotEmpty ? configured.first : providers.first,
    );
    final isAuto = widget.router.selectedModelId.toLowerCase() == 'auto';

    return Container(
      width: 340,
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.borderStrong),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p10,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(
                child: Text('MODEL & PROVIDER ROUTER', style: t.type.caption),
              ),
              IcIconButton(
                icon: 'x',
                tooltip: 'Close',
                size: 24,
                onPressed: widget.onClose,
              ),
            ],
          ),
          NakedButton(
            semanticLabel: 'chat/router:auto',
            onPressed: () => widget.onSelectModel('auto'),
            builder: (_, _, _) => Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p10,
                vertical: t.space.p8,
              ),
              decoration: BoxDecoration(
                color: isAuto
                    ? t.colors.accent.withValues(alpha: 0.16)
                    : t.colors.recessed,
                borderRadius: BorderRadius.circular(t.radii.button),
                border: Border.all(
                  color: isAuto ? t.colors.accent : t.colors.border,
                ),
              ),
              child: Row(
                spacing: t.space.p8,
                children: [
                  IcIcon(name: 'sparkles', size: 15, color: t.colors.accent),
                  Expanded(
                    child: Text(
                      'IntoChat Auto (Smart Router) · Best local/cloud per turn',
                      style: t.type.controlLabel,
                    ),
                  ),
                ],
              ),
            ),
          ),
          Text(
            'CONNECTED PROVIDERS (GRAY = UNCONFIGURED)',
            style: t.type.caption,
          ),
          Wrap(
            spacing: t.space.p8,
            runSpacing: t.space.p8,
            children: [
              for (final p in providers)
                NakedButton(
                  semanticLabel: 'chat/provider:${p.providerId}',
                  onPressed: p.isConfigured
                      ? () => setState(() => _focusedProviderId = p.providerId)
                      : null,
                  builder: (_, _, _) => Opacity(
                    opacity: p.isConfigured ? 1.0 : 0.35,
                    child: Container(
                      padding: const EdgeInsets.all(6),
                      decoration: BoxDecoration(
                        color:
                            p.providerId == activeProvider.providerId &&
                                p.isConfigured
                            ? t.colors.accent.withValues(alpha: 0.14)
                            : t.colors.recessed,
                        borderRadius: BorderRadius.circular(t.radii.button),
                        border: Border.all(
                          color:
                              p.providerId == activeProvider.providerId &&
                                  p.isConfigured
                              ? t.colors.accent
                              : t.colors.border,
                        ),
                      ),
                      child: IcBrandIcon(assetId: p.brandAsset, size: 22),
                    ),
                  ),
                ),
            ],
          ),
          if (activeProvider.models.isNotEmpty) ...[
            Text(
              '${activeProvider.displayName.toUpperCase()} MODELS',
              style: t.type.caption,
            ),
            for (final m in activeProvider.models)
              NakedButton(
                semanticLabel: 'chat/model:${m.modelId}',
                onPressed: activeProvider.isConfigured
                    ? () => widget.onSelectModel(m.modelId)
                    : null,
                builder: (_, state, _) {
                  final sel = widget.router.selectedModelId == m.modelId;
                  return Container(
                    padding: EdgeInsets.symmetric(
                      horizontal: t.space.p10,
                      vertical: t.space.p8,
                    ),
                    decoration: BoxDecoration(
                      color: sel || state.isHovered
                          ? t.colors.recessed
                          : const Color(0x00000000),
                      borderRadius: BorderRadius.circular(t.radii.button),
                      border: Border.all(
                        color: sel ? t.colors.accent : t.colors.border,
                      ),
                    ),
                    child: Row(
                      spacing: t.space.p8,
                      children: [
                        Expanded(
                          child: Text(
                            m.displayName,
                            style: t.type.controlLabel,
                          ),
                        ),
                        Text(m.subtitle, style: t.type.caption),
                      ],
                    ),
                  );
                },
              ),
          ],
          IcButton(
            label: 'Configure Providers…',
            icon: 'sliders',
            size: IcControlSize.sm,
            tone: IcButtonTone.secondary,
            onPressed: widget.onConfigureProviders,
          ),
        ],
      ),
    );
  }
}
