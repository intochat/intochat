import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../design/patterns/patterns.dart';
import '../../nodes/actions/button_nodes.dart';
import '../../nodes/core/node_common.dart';
import '../../nodes/core/node_renderer.dart';
import '../../nodes/feedback/empty_and_error_nodes.dart';
import '../../nodes/node_context.dart';
import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/brand_visuals.dart';
import '../../theme/mix/ui_theme.dart';
import '../../wire/wire.dart';
import '../model_label.dart';
import '../voice_clip_card.dart';
import 'chat_stall_recovery_card.dart';
import 'chat_timeline_helpers.dart';
import 'chat_tools_summary.dart';

class ChatAssistantMessageBubble extends StatelessWidget {
  const ChatAssistantMessageBubble({
    super.key,
    required this.message,
    required this.ctx,
    this.modelNames = const <String, String>{},
    this.textOverride,
    this.readAloud = false,
    this.reading = false,
    this.onReadAloud,
    this.giReceipt,
    this.onSwitchToSpark,
    this.onInhibitAndRetry,
    this.onExportSkill,
  });

  final MessageNode message;
  final NodeContext ctx;
  final Map<String, String> modelNames;
  final String? textOverride;
  final bool readAloud;
  final bool reading;
  final ValueChanged<String>? onReadAloud;
  final UiGiTurnReceipt? giReceipt;
  final VoidCallback? onSwitchToSpark;
  final VoidCallback? onInhibitAndRetry;
  final VoidCallback? onExportSkill;

  static Widget? _modelIcon(String? providerIcon, String? label) {
    final spec = BrandVisuals.tryForIconKey(providerIcon, label: label);
    return spec == null ? null : IcBrandIcon(spec: spec, size: 13);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final text = textOverride ?? message.text;
    final activities = message.activities ?? const <ActivityNode>[];
    final cards = message.cards ?? const <Node>[];
    final attachments = message.attachments ?? const <AttachmentNode>[];
    final isRunning =
        parseMessageStatus(message.status) == WireMessageStatus.running;
    final hasRunningActivity = activities.any(
      (a) => parseActivityStatus(a.status) == WireActivityStatus.running,
    );
    final explicitModelLabel = message.modelLabel;
    final rawChipModel =
        (explicitModelLabel != null && explicitModelLabel.trim().isNotEmpty)
        ? explicitModelLabel
        : message.model;
    final formattedChipLabel = rawChipModel != null
        ? modelLabel(rawChipModel, modelNames)
        : null;
    final retry = message.retry;
    final regenerate = retry != null && isRegenerateRetryKey(retry.key)
        ? retry
        : null;
    final failedRetry = regenerate == null ? retry : null;
    final sender = message.sender;
    final showRoomAgentBadge =
        sender != null && sender.kind == SenderKind.agent && sender.roomScoped;
    final agentBadgeLabel =
        sender != null && sender.displayName.trim().isNotEmpty
        ? sender.displayName.trim()
        : '@Ino · Room only';
    final copyText = text.trim();

    return Align(
      alignment: Alignment.centerLeft,
      child: UiAssistantMessage(
        keepActionsVisible: reading,
        model: displayModelName(formattedChipLabel),
        modelKey: ValueKey('msg-model:${message.id}'),
        modelIcon: _modelIcon(message.providerIcon, formattedChipLabel),
        giReceipt: giReceipt,
        actions: [
          if (copyText.isNotEmpty && !isRunning)
            UiMessageAction(
              key: const Key('ui_copy_message'),
              icon: LucideIcons.copy,
              hint: 'Copy',
              onTap: () =>
                  unawaited(Clipboard.setData(ClipboardData(text: copyText))),
            ),
          if (regenerate != null && regenerate.enabled && ctx.interactive)
            UiMessageAction(
              key: ValueKey(regenerate.key),
              icon: LucideIcons.refreshCw,
              hint: regenerate.label,
              onTap: () => unawaited(
                pressCommand(regenerate.key, regenerate.command, ctx, context),
              ),
            ),
          if (readAloud &&
              ctx.speak != null &&
              !isRunning &&
              copyText.isNotEmpty)
            UiMessageAction(
              key: ValueKey('message-read-aloud:${message.id}'),
              icon: reading ? LucideIcons.square : LucideIcons.volume2,
              hint: reading ? 'Stop reading' : 'Read aloud',
              onTap: () => onReadAloud?.call(text),
            ),
        ],
        above: [
          if (showRoomAgentBadge)
            UiTag(
              agentBadgeLabel,
              key: ValueKey('msg-agent-badge:${message.id}'),
              tone: UiNodeTone.accent,
              icon: LucideIcons.sparkles,
            ),
          if (activities.isNotEmpty)
            ChatToolsSummary(
              key: ValueKey('msg-tools:${message.id}'),
              activities: activities,
            ),
        ],
        body: Column(
          key: ValueKey('msg-text:${message.id}'),
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            if (text.isNotEmpty) UiAssistantMarkdown(text),
            if (isRunning && !hasRunningActivity) ...[
              if (text.isNotEmpty) const SizedBox(height: 6),
              Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  UiLottie(
                    asset: 'assets/lottie/ino_thinking.json',
                    width: 20,
                    height: 20,
                    fallbackIcon: 'sparkles',
                    fallbackColor: c.working,
                  ),
                  const SizedBox(width: 6),
                  Text(
                    'Ino is thinking…',
                    style: UiType.of(context).caption
                        .copyWith(color: c.textMuted),
                  ),
                ],
              ),
            ],
          ],
        ),
        below: [
          for (final a in attachments)
            parseAttachmentKind(a.kind) == WireAttachmentKind.voiceNote
                ? VoiceClipCard(attachment: a, ctx: ctx)
                : AttachmentPreviewCard(attachment: a, ctx: ctx),
          for (final card in cards) NodeRenderer.render(card, ctx),
          if (giReceipt != null && !isRunning)
            ChatGiReceiptInlineActions(
              messageId: message.id,
              receipt: giReceipt!,
              onInhibitAndRetry: onInhibitAndRetry,
              onExportSkill: onExportSkill,
            ),
          if (message.error case final error?)
            if (isChatStallOrTimeoutError(error))
              ChatStallRecoveryCard(
                key: ValueKey('msg-stall-recovery:${message.id}'),
                error: error,
                onSwitchToSpark: onSwitchToSpark,
                onRetry:
                    failedRetry != null &&
                        failedRetry.enabled &&
                        ctx.interactive
                    ? () => unawaited(
                        pressCommand(
                          failedRetry.key,
                          failedRetry.command,
                          ctx,
                          context,
                        ),
                      )
                    : null,
              )
            else
              ErrorLineView(
                key: ValueKey('msg-error:${message.id}'),
                node: ErrorLineNode(
                  what: error.what,
                  detail: error.detail,
                  action: null,
                ),
                ctx: ctx,
              ),
          if (failedRetry != null &&
              (message.error == null ||
                  !isChatStallOrTimeoutError(message.error!)))
            keyedControl(
              failedRetry.key,
              UiMixButton.preset(
                label: failedRetry.label,
                style: UiMixButtonStyle.secondary,
                iconData: LucideIcons.rotateCcw,
                compact: true,
                onPressed: failedRetry.enabled && ctx.interactive
                    ? () => pressCommand(
                        failedRetry.key,
                        failedRetry.command,
                        ctx,
                        context,
                      )
                    : null,
              ),
            ),
        ],
      ),
    );
  }
}
