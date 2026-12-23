import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';
import 'chat_composer_widgets.dart';

class ChatThreadComposerBar extends StatelessWidget {
  const ChatThreadComposerBar({
    super.key,
    required this.focused,
    required this.controller,
    required this.focusNode,
    required this.placeholder,
    required this.canAttach,
    required this.uploadingAttachment,
    required this.onPickAttachment,
    required this.onKeyEvent,
    required this.onChanged,
    required this.voiceButton,
    required this.submitButton,
    this.modelPillBuilder,
    this.workProgressBar,
    this.stagedAttachments = const [],
  });

  final bool focused;
  final TextEditingController controller;
  final FocusNode focusNode;
  final String placeholder;
  final bool canAttach;
  final bool uploadingAttachment;
  final VoidCallback onPickAttachment;
  final FocusOnKeyEventCallback onKeyEvent;
  final ValueChanged<String> onChanged;
  final Widget voiceButton;
  final Widget submitButton;
  final Widget Function(double maxTriggerWidth)? modelPillBuilder;
  final Widget? workProgressBar;
  final List<ChatStagedAttachmentItem> stagedAttachments;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return AnimatedContainer(
      key: const ValueKey('chat-composer'),
      duration: UiMotion.effectiveDuration(context, t.fast),
      padding: const EdgeInsets.all(8),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.panel),
        border: Border.all(
          color: focused ? c.accent : c.borderInput,
          width: focused ? 1.5 : 1,
        ),
        boxShadow: [
          if (focused) BoxShadow(color: c.ring, spreadRadius: 3),
          ...UiShadows.lg(c),
        ],
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          ?workProgressBar,
          if (stagedAttachments.isNotEmpty)
            ChatStagedAttachmentsBar(
              items: stagedAttachments,
              compact: true,
              padding: const EdgeInsets.fromLTRB(4, 2, 4, 6),
            ),
          LayoutBuilder(
            builder: (context, composerBox) {
              final maxW = composerBox.hasBoundedWidth
                  ? composerBox.maxWidth
                  : 740.0;
              final compactComposer = maxW < 480;
              final modelMaxWidth = compactComposer
                  ? math.max(72.0, math.min(144.0, maxW * 0.34))
                  : math.min(168.0, maxW * 0.28);

              final attachButton = UiMixIconButton(
                key: const ValueKey('chat-composer-attach'),
                icon: LucideIcons.paperclip,
                tooltip: canAttach
                    ? 'Attach file or image'
                    : (uploadingAttachment
                          ? 'Uploading attachment…'
                          : 'Attach file'),
                size: compactComposer ? 44 : 38,
                iconSize: compactComposer ? 17 : 18,
                onPressed: canAttach ? onPickAttachment : null,
              );

              final textField = Focus(
                onKeyEvent: onKeyEvent,
                child: NakedTextField(
                  key: const ValueKey('chat-composer-input'),
                  controller: controller,
                  focusNode: focusNode,
                  minLines: 1,
                  maxLines: 8,
                  style: UiType.textStyle(14, color: c.textStrong, height: 1.5),
                  cursorColor: c.accent,
                  onChanged: onChanged,
                  builder: (context, state, editable) => Padding(
                    padding: EdgeInsets.symmetric(
                      horizontal: compactComposer ? 6 : 4,
                      vertical: compactComposer ? 6 : 8,
                    ),
                    child: Stack(
                      alignment: Alignment.centerLeft,
                      children: [
                        if (controller.text.isEmpty)
                          IgnorePointer(
                            child: Text(
                              placeholder,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: UiType.textStyle(14, color: c.textSubtle),
                            ),
                          ),
                        editable,
                      ],
                    ),
                  ),
                ),
              );

              final modelPill = modelPillBuilder?.call(modelMaxWidth);

              if (compactComposer) {
                return Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    textField,
                    const SizedBox(height: 4),
                    Row(
                      children: [
                        attachButton,
                        if (modelPill != null) ...[
                          const SizedBox(width: 4),
                          Expanded(
                            child: Align(
                              alignment: Alignment.centerLeft,
                              child: modelPill,
                            ),
                          ),
                        ] else
                          const Spacer(),
                        const SizedBox(width: 4),
                        voiceButton,
                        const SizedBox(width: 4),
                        submitButton,
                      ],
                    ),
                  ],
                );
              }

              return Row(
                crossAxisAlignment: CrossAxisAlignment.end,
                children: [
                  attachButton,
                  const SizedBox(width: 6),
                  Expanded(child: textField),
                  if (modelPill != null) ...[
                    const SizedBox(width: 4),
                    Flexible(flex: 0, child: modelPill),
                  ],
                  const SizedBox(width: 4),
                  voiceButton,
                  const SizedBox(width: 4),
                  submitButton,
                ],
              );
            },
          ),
        ],
      ),
    );
  }
}
