import 'dart:async';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart' hide Focus;
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../core/mention_parser.dart';
import '../../design/keys.dart';
import '../../design/patterns/patterns.dart';
import '../../design/stage/prompt_dock.dart';
import '../../nodes/actions/button_nodes.dart';
import '../../nodes/core/node_renderer.dart';
import '../../nodes/node_context.dart';
import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../widgets/voice/ui_voice_input.dart';
import '../../wire/wire.dart';
import 'chat_composer_widgets.dart';

class ChatConversationDock extends StatelessWidget {
  const ChatConversationDock({
    super.key,
    required this.maxColumnWidth,
    required this.node,
    required this.ctx,
    required this.controller,
    required this.composerFocus,
    required this.dockFocus,
    required this.composerEnabled,
    required this.submitting,
    required this.uploadingAttachment,
    required this.suppressWaitingDefault,
    required this.chattingAboutWaiting,
    required this.stagedAttachments,
    required this.activeMention,
    required this.mentionCandidates,
    required this.mentionSelectedIndex,
    required this.onChatAboutWaiting,
    required this.onReturnToWaiting,
    required this.onStop,
    required this.onInsertMention,
    required this.onRemoveStagedAttachment,
    required this.onPickAttachment,
    required this.onComposerKey,
    required this.onDictationDraft,
    required this.onSendVoiceNote,
    required this.onSubmit,
    this.dockedPrompt,
  });

  final double maxColumnWidth;
  final ConversationNode node;
  final NodeContext ctx;
  final TextEditingController controller;
  final FocusNode composerFocus;
  final FocusNode dockFocus;
  final bool composerEnabled;
  final bool submitting;
  final bool uploadingAttachment;
  final bool suppressWaitingDefault;
  final bool chattingAboutWaiting;
  final List<AttachmentNode> stagedAttachments;
  final ActiveMentionToken? activeMention;
  final List<String> mentionCandidates;
  final int mentionSelectedIndex;
  final VoidCallback onChatAboutWaiting;
  final VoidCallback onReturnToWaiting;
  final VoidCallback onStop;
  final void Function(ActiveMentionToken token, String handle) onInsertMention;
  final ValueChanged<int> onRemoveStagedAttachment;
  final VoidCallback onPickAttachment;
  final FocusOnKeyEventCallback onComposerKey;
  final ValueChanged<String> onDictationDraft;
  final Future<void> Function(Uint8List audio, String mimeType) onSendVoiceNote;
  final VoidCallback onSubmit;
  final DockedPromptComposer? dockedPrompt;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final waiting = node.waiting;
    if (dockedPrompt != null) {
      return UiComposerDockSurface(
        maxWidth: maxColumnWidth,
        padding: const EdgeInsets.fromLTRB(24, 10, 24, 16),
        gradientFade: false,
        child: dockedPrompt!,
      );
    }

    final stop = node.stop;
    final composer = node.composer;
    final focused = composerFocus.hasFocus;
    final canSend =
        composerEnabled &&
        (controller.text.trim().isNotEmpty || stagedAttachments.isNotEmpty);
    final canHoldVoiceNote = ctx.uploadAttachment != null;
    final compact = MediaQuery.sizeOf(context).width < 600;
    final attachBtnSize = compact ? 44.0 : 38.0;

    return UiComposerDockSurface(
      maxWidth: maxColumnWidth,
      padding: const EdgeInsets.fromLTRB(24, 10, 24, 16),
      gradientFade: false,
      contentKey: waiting != null && !chattingAboutWaiting,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (waiting != null && !chattingAboutWaiting)
            ConstrainedBox(
              constraints: const BoxConstraints(maxHeight: 380),
              child: SingleChildScrollView(
                child: Semantics(
                  liveRegion: true,
                  label: 'Waiting for your response',
                  child: PromptScope(
                    docked: true,
                    suppressDefault: suppressWaitingDefault,
                    onChat: onChatAboutWaiting,
                    child: PromptKeys(
                      focusNode: dockFocus,
                      autofocus: !suppressWaitingDefault,
                      defaultSelection: !suppressWaitingDefault,
                      child: NodeRenderer.render(waiting, ctx.deeper()),
                    ),
                  ),
                ),
              ),
            )
          else
            Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (waiting != null && chattingAboutWaiting)
                  ChatWaitingReturnBanner(onReturn: onReturnToWaiting),
                if (stop != null)
                  ChatStopHintBar(
                    label: stop.label,
                    enabled: stop.enabled && ctx.interactive,
                    onTap: onStop,
                  ),
                if (composer.activeContextLabel case final ctxLabel?
                    when ctxLabel.trim().isNotEmpty)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 8),
                    child: Align(
                      alignment: Alignment.centerLeft,
                      child: ChatActiveContextChip(
                        label: ctxLabel.trim(),
                        onClear:
                            ctx.interactive && composer.onClearContext != null
                            ? () => unawaited(
                                pressCommand(
                                  'composer-clear-context',
                                  composer.onClearContext,
                                  ctx,
                                  null,
                                ),
                              )
                            : null,
                      ),
                    ),
                  ),
                if (activeMention != null && mentionCandidates.isNotEmpty)
                  ChatMentionPills(
                    candidates: mentionCandidates,
                    selectedIndex: mentionSelectedIndex,
                    onSelect: (handle) =>
                        onInsertMention(activeMention!, handle),
                  ),
                ChatStagedAttachmentsBar(
                  spacing: 8,
                  items: [
                    for (var i = 0; i < stagedAttachments.length; i++)
                      ChatStagedAttachmentItem(
                        id: stagedAttachments[i].id,
                        kind: stagedAttachments[i].kind,
                        label:
                            parseAttachmentKind(stagedAttachments[i].kind) ==
                                WireAttachmentKind.voiceNote
                            ? 'Voice note'
                            : stagedAttachments[i].fileName,
                        chipKey: ValueKey(
                          'staged-attachment:${stagedAttachments[i].id}',
                        ),
                        onRemove: () => onRemoveStagedAttachment(i),
                      ),
                  ],
                ),
                UiComposerFrame(
                  focused: focused,
                  padding: const EdgeInsets.fromLTRB(14, 8, 8, 8),
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.end,
                    children: [
                      if (canHoldVoiceNote) ...[
                        UiMixIconButton(
                          key: const ValueKey('composer-attach'),
                          tooltip: 'Attach a file',
                          size: attachBtnSize,
                          iconSize: 18,
                          icon: LucideIcons.paperclip,
                          onPressed: composerEnabled && !uploadingAttachment
                              ? onPickAttachment
                              : null,
                        ),
                        const SizedBox(width: 4),
                      ],
                      Expanded(
                        child: Focus(
                          onKeyEvent: onComposerKey,
                          child: TextField(
                            controller: controller,
                            focusNode: composerFocus,
                            enabled: composer.enabled && ctx.interactive,
                            minLines: 1,
                            maxLines: 6,
                            keyboardType: TextInputType.multiline,
                            textInputAction: TextInputAction.newline,
                            style: UiType.textStyle(
                              14,
                              color: c.textStrong,
                              height: 1.45,
                            ),
                            decoration: InputDecoration(
                              isDense: true,
                              filled: false,
                              border: InputBorder.none,
                              enabledBorder: InputBorder.none,
                              focusedBorder: InputBorder.none,
                              disabledBorder: InputBorder.none,
                              contentPadding: const EdgeInsets.symmetric(
                                vertical: 9,
                              ),
                              hintText: composer.placeholder,
                              hintStyle: UiType.textStyle(
                                14,
                                color: c.textSubtle,
                                height: 1.45,
                              ),
                            ),
                          ),
                        ),
                      ),
                      if (composer.dictation) ...[
                        const SizedBox(width: 8),
                        UiVoiceInput(
                          enabled: composerEnabled,
                          onTranscribe: ctx.transcribe,
                          onDraft: onDictationDraft,
                        ),
                      ],
                      const SizedBox(width: 8),
                      if (canHoldVoiceNote && !canSend && !submitting)
                        UiVoiceInput(
                          key: const ValueKey('composer-voice-note'),
                          enabled: composerEnabled,
                          holdToRecord: true,
                          label: 'Hold to record a voice note',
                          onAudio: onSendVoiceNote,
                        )
                      else
                        UiComposerSubmitButton(
                          key: const ValueKey('composer-send'),
                          enabled: canSend,
                          busy: submitting,
                          onSend: onSubmit,
                        ),
                    ],
                  ),
                ),
              ],
            ),
        ],
      ),
    );
  }
}
