import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/features/chat/cards/prompt_dock.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_view_model.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_voice_call_sheet.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Page 10 v8.2 Chat Composer Bar with compact IC/Auto pill, `+` Attach button,
/// attachment chips, live dictation Mic toggle, and inline Voice Call / Approval docks.
final class ChatComposerBar extends StatelessWidget {
  const ChatComposerBar({
    super.key,
    required this.vm,
    required this.controller,
    required this.voiceCallOpen,
    required this.onToggleRoutingMenu,
    required this.onPickAttachments,
    required this.onToggleDictation,
    required this.onSubmit,
    required this.onEndVoiceCall,
    this.hydrationBanner,
  });

  final ChatViewModel vm;
  final TextEditingController controller;
  final bool voiceCallOpen;
  final VoidCallback onToggleRoutingMenu;
  final VoidCallback onPickAttachments;
  final VoidCallback onToggleDictation;
  final VoidCallback onSubmit;
  final VoidCallback onEndVoiceCall;
  final Widget? hydrationBanner;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Padding(
      padding: EdgeInsets.fromLTRB(
        t.space.p20,
        t.space.p8,
        t.space.p20,
        t.space.p16,
      ),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 720),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.end,
            spacing: t.space.p8,
            children: [
              ?hydrationBanner,
              if (voiceCallOpen)
                ChatVoiceCallSheet(
                  talkUri: vm.talkWebSocketUri,
                  isAssistantSpeaking: vm.isStreaming,
                  lastReplyPreview: vm.streamText.isNotEmpty
                      ? vm.streamText
                      : vm.messages.reversed
                                .where((m) => m.role == 'assistant')
                                .firstOrNull
                                ?.text ??
                            '',
                  onSendUtterance: (utterance) =>
                      unawaited(vm.sendMessage.execute(utterance)),
                  onInterrupt: () => unawaited(vm.stopTurn()),
                  onEndCall: onEndVoiceCall,
                ),
              if (vm.pendingApprovalCard case final pending?)
                IcPromptDock(
                  title: pending.title,
                  summary: 'Needs your approval · Press 1–2 or Esc',
                  options: const [
                    DockPromptOption(
                      id: 'approve',
                      label: 'Allow once',
                      isPrimary: true,
                    ),
                    DockPromptOption(id: 'deny', label: 'Deny'),
                  ],
                  onSelect: (opt) => unawaited(
                    vm.answerApproval(pending.cardId, opt.id == 'approve'),
                  ),
                  onChatAboutThis: () =>
                      unawaited(vm.answerApproval(pending.cardId, false)),
                ),
              if (vm.pendingAttachments.isNotEmpty)
                Align(
                  alignment: Alignment.centerLeft,
                  child: Wrap(
                    spacing: t.space.p6,
                    runSpacing: t.space.p6,
                    children: [
                      for (final path in vm.pendingAttachments)
                        IcButton(
                          label: '${path.split(RegExp(r'[/\\]')).last} ×',
                          icon: 'paperclip',
                          size: IcControlSize.sm,
                          tone: IcButtonTone.secondary,
                          onPressed: () => vm.removeAttachment(path),
                        ),
                    ],
                  ),
                ),
              Container(
                padding: EdgeInsets.symmetric(
                  horizontal: t.space.p12,
                  vertical: t.space.p8,
                ),
                decoration: BoxDecoration(
                  color: t.colors.vellumPill,
                  borderRadius: BorderRadius.circular(t.radii.cardV81),
                  border: Border.all(
                    color: vm.isDictating
                        ? t.colors.accent
                        : t.colors.borderStrong,
                  ),
                  boxShadow: t.elevation.md,
                ),
                child: LayoutBuilder(
                  builder: (_, compBox) {
                    final compactComposer =
                        compBox.maxWidth.isFinite && compBox.maxWidth < 380;
                    return Row(
                      crossAxisAlignment: CrossAxisAlignment.center,
                      spacing: t.space.p8,
                      children: [
                        if (compactComposer)
                          NakedButton(
                            semanticLabel: 'chat/btn:auto-routing',
                            onPressed: onToggleRoutingMenu,
                            builder: (_, _, _) => Container(
                              width: 30,
                              height: 30,
                              alignment: Alignment.center,
                              decoration: BoxDecoration(
                                color: t.colors.surfaceInk,
                                borderRadius: BorderRadius.circular(
                                  t.radii.controlV81,
                                ),
                              ),
                              child: IcBrandIcon(
                                assetId: vm.activeProviderBrandAsset,
                                size: 16,
                              ),
                            ),
                          )
                        else
                          Row(
                            mainAxisSize: MainAxisSize.min,
                            spacing: 6,
                            children: [
                              Container(
                                width: 30,
                                height: 30,
                                alignment: Alignment.center,
                                decoration: BoxDecoration(
                                  color: t.colors.surfaceInk,
                                  borderRadius: BorderRadius.circular(
                                    t.radii.controlV81,
                                  ),
                                ),
                                child: IcBrandIcon(
                                  assetId: vm.activeProviderBrandAsset,
                                  size: 16,
                                ),
                              ),
                              IcButton(
                                semanticsId: 'chat/btn:auto-routing',
                                label: vm.activeModelLabel,
                                tone: IcButtonTone.ghost,
                                size: IcControlSize.sm,
                                onPressed: onToggleRoutingMenu,
                              ),
                            ],
                          ),
                        IcIconButton(
                          semanticsId: 'chat/btn:attach',
                          icon: 'plus',
                          tooltip: 'Attach files or images',
                          size: 30,
                          onPressed: onPickAttachments,
                        ),
                        Expanded(
                          child: IcTextBox(
                            semanticsId: 'chat/textbox:prompt',
                            controller: controller,
                            placeholder: vm.isDictating
                                ? 'Listening… click Mic to transcribe'
                                : 'Ask IntoChat anything…',
                            onSubmitted: (_) => onSubmit(),
                          ),
                        ),
                        IcIconButton(
                          semanticsId: 'chat/btn:voice-mode',
                          icon: vm.isDictating ? 'square' : 'mic',
                          tooltip: vm.isDictating
                              ? 'Stop dictation'
                              : 'Dictate prompt (Live STT)',
                          size: 32,
                          onPressed: onToggleDictation,
                        ),
                        if (vm.isStreaming)
                          IcButton(
                            semanticsId: 'chat/btn:stop',
                            label: 'Stop',
                            icon: 'square',
                            tone: IcButtonTone.danger,
                            size: IcControlSize.sm,
                            onPressed: () => unawaited(vm.stopTurn()),
                          )
                        else
                          IcButton(
                            semanticsId: 'chat/btn:send',
                            label: compactComposer ? '' : 'Send',
                            icon: 'send',
                            tone: IcButtonTone.primary,
                            size: IcControlSize.sm,
                            onPressed: onSubmit,
                          ),
                      ],
                    );
                  },
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
