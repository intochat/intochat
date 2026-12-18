import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../calls/call_api.dart';
import '../../composition/shell_activation.dart';
import '../../core/friendly_error_banner.dart';
import '../../core/friendly_error_formatter.dart';
import '../../design/patterns/patterns.dart';
import '../../nodes/node_context.dart';
import '../../wire/wire.dart';
import '../model_picker.dart';
import '../thread_header.dart';

class ChatConversationHeader extends StatelessWidget {
  const ChatConversationHeader({
    super.key,
    required this.title,
    required this.presence,
    required this.avatarKind,
    required this.composer,
    required this.ctx,
    required this.models,
    required this.activeModelId,
    required this.optimisticModelId,
    required this.selectModel,
    required this.pinModel,
    required this.onSelectModel,
    required this.talkConversation,
    required this.callApi,
    required this.inCall,
    required this.startingCall,
    required this.callPlanError,
    required this.onStartCall,
    required this.onRetryCall,
    required this.onDismissCallError,
  });

  final String title;
  final String? presence;
  final String? avatarKind;
  final ComposerNode composer;
  final NodeContext ctx;
  final List<ModelChoice> models;
  final String? activeModelId;
  final String? optimisticModelId;
  final ModelSelectNode? selectModel;
  final ModelSelectNode? pinModel;
  final void Function(ModelSelectNode picker, String modelId) onSelectModel;
  final String? talkConversation;
  final CallApi? callApi;
  final bool inCall;
  final bool startingCall;
  final FriendlyError? callPlanError;
  final void Function({required bool videoEnabled}) onStartCall;
  final VoidCallback onRetryCall;
  final VoidCallback onDismissCallError;

  @override
  Widget build(BuildContext context) {
    final avatar = parseAvatarKind(avatarKind);
    final effectiveModelId = optimisticModelId ?? activeModelId;
    final effectiveModelLabel = optimisticModelId != null
        ? null
        : composer.activeModelLabel;
    final effectiveProviderIcon = optimisticModelId != null
        ? null
        : composer.activeProviderIcon;

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        LayoutBuilder(
          builder: (context, constraints) {
            final compactHeader =
                constraints.hasBoundedWidth && constraints.maxWidth < 460;
            return UiThreadHeader(
              title: title,
              leading: threadLeading(avatar, title),
              status: presence,
              statusIcon: presenceIcon(presence),
              actions: [
                if (models.isNotEmpty) ...[
                  ModelPickerButton(
                    key: const ValueKey('thread-header-model-pill'),
                    models: models,
                    activeModelId: effectiveModelId,
                    activeModelLabel: effectiveModelLabel,
                    activeProviderIcon: effectiveProviderIcon,
                    enabled: ctx.interactive,
                    maxTriggerWidth: compactHeader ? 128 : 200,
                    onSelect: selectModel == null
                        ? null
                        : (id) => onSelectModel(selectModel!, id),
                    onPin: pinModel == null
                        ? null
                        : (id) => onSelectModel(pinModel!, id),
                    onSaveProviderKey: ctx.callNeuron != null
                        ? (providerId, apiKey) async {
                            await ctx.callNeuron!(
                              'ai.models',
                              'main',
                              'SaveProviderCredential',
                              [providerId, apiKey],
                            );
                          }
                        : null,
                    onOpenApiKeys: ctx.onActivate != null
                        ? () => ctx.onActivate!(
                            WorkspaceAppActivation.settings(
                              tab: 'keys',
                              section: 'keys',
                            ),
                          )
                        : null,
                  ),
                  const SizedBox(width: 6),
                ],
                if ((talkConversation != null || callApi != null) &&
                    ctx.enabled)
                  UiIconBtn(
                    key: const ValueKey('thread-header-call'),
                    icon: inCall ? LucideIcons.phoneOff : LucideIcons.phone,
                    hint: inCall ? 'End call' : 'Call $title',
                    onTap: startingCall
                        ? null
                        : () => onStartCall(videoEnabled: false),
                  ),
                if (callApi != null && ctx.enabled)
                  UiIconBtn(
                    key: const ValueKey('thread-header-video-call'),
                    icon: LucideIcons.video,
                    hint: 'Video call $title',
                    onTap: startingCall
                        ? null
                        : () => onStartCall(videoEnabled: true),
                  ),
              ],
            );
          },
        ),
        if (callPlanError != null)
          FriendlyErrorBanner(
            key: const ValueKey('call-plan-error-banner'),
            error: callPlanError!,
            detailsTitle: 'Call diagnostics',
            onRetry: startingCall ? null : onRetryCall,
            onDismiss: onDismissCallError,
          ),
      ],
    );
  }
}
