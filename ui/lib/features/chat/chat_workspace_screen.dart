import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/features/chat/cards/prompt_dock.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_message_bubble.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_provider_router_popover.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_sidebar.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_view_model.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_voice_call_sheet.dart';

final class ChatWorkspaceScreen extends StatefulWidget {
  const ChatWorkspaceScreen({
    super.key,
    required this.viewModel,
    required this.onOpenSettings,
    required this.onOpenApp,
    required this.onToggleTheme,
    this.onToggleCompanion,
    this.onOpenConsole,
    this.userName = 'Owner',
  });

  final ChatViewModel viewModel;
  final ValueChanged<String?> onOpenSettings;
  final ValueChanged<String> onOpenApp;
  final VoidCallback onToggleTheme;
  final VoidCallback? onToggleCompanion;
  final VoidCallback? onOpenConsole;
  final String userName;

  @override
  State<ChatWorkspaceScreen> createState() => _ChatWorkspaceScreenState();
}

final class _ChatWorkspaceScreenState extends State<ChatWorkspaceScreen> {
  final TextEditingController _composer = TextEditingController();
  bool _routingMenuOpen = false;
  bool _voiceCallOpen = false;

  @override
  void initState() {
    super.initState();
    unawaited(widget.viewModel.loadHistory.execute());
  }

  @override
  void dispose() {
    _composer.dispose();
    super.dispose();
  }

  void _submit() {
    final text = _composer.text.trim();
    if (text.isEmpty) return;
    _composer.clear();
    unawaited(widget.viewModel.sendMessage.execute(text));
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return ListenableBuilder(
      listenable: Listenable.merge([
        widget.viewModel,
        widget.viewModel.loadHistory,
        widget.viewModel.sendMessage,
      ]),
      builder: (ctx, _) {
        final vm = widget.viewModel;
        final paneRadius = BorderRadius.circular(t.radii.shellPane);
        final chatSheet = ClipRRect(
          borderRadius: paneRadius,
          child: Container(
            decoration: BoxDecoration(
              color: t.colors.canvas,
              borderRadius: paneRadius,
              border: Border.all(color: t.colors.border),
            ),
            child: Stack(
              children: [
                Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    _buildHeader(t, vm),
                    if (vm.errorMessage != null) _buildErrorBanner(t, vm),
                    Expanded(child: _buildTimeline(t, vm)),
                    _buildComposer(t, vm),
                  ],
                ),
                if (_routingMenuOpen)
                  Positioned(
                    left: t.space.p20,
                    bottom: 76,
                    child: ChatProviderRouterPopover(
                      router: vm.router,
                      onSelectModel: (modelId) {
                        setState(() => _routingMenuOpen = false);
                        unawaited(vm.selectModel(modelId));
                      },
                      onConfigureProviders: () {
                        setState(() => _routingMenuOpen = false);
                        widget.onOpenSettings('ai');
                      },
                      onClose: () => setState(() => _routingMenuOpen = false),
                    ),
                  ),
              ],
            ),
          ),
        );

        return LayoutBuilder(
          builder: (_, constraints) {
            if (constraints.maxWidth.isFinite && constraints.maxWidth < 600) {
              return Container(
                color: t.colors.vellum,
                padding: EdgeInsets.all(t.space.p8),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: t.space.p8,
                  children: [
                    Expanded(child: chatSheet),
                    IcMobilePillDock(
                      items: const [
                        NavItemUiModel(id: 'chat', label: 'Chat', icon: 'messages-square', selected: true),
                        NavItemUiModel(id: 'notes', label: 'Notes', icon: 'file-text'),
                        NavItemUiModel(id: 'tasks', label: 'Tasks', icon: 'check-square'),
                        NavItemUiModel(id: 'spaces', label: 'Spaces', icon: 'users'),
                        NavItemUiModel(id: 'settings', label: 'Settings', icon: 'settings'),
                      ],
                      onSelectItem: (item) {
                        if (item.id == 'settings') {
                          widget.onOpenSettings(null);
                        } else if (item.id != 'chat') {
                          widget.onOpenApp(item.id);
                        }
                      },
                    ),
                  ],
                ),
              );
            }

            return Container(
              color: t.colors.vellum,
              padding: EdgeInsets.all(t.space.p10),
              child: Row(
                spacing: t.space.p10,
                children: [
                  ChatSidebar(
                    threads: vm.threads,
                    activeThreadId: vm.activeThreadId,
                    userName: widget.userName,
                    onSelectThread: (id) => unawaited(vm.selectThread(id)),
                    onDeleteThread: (id) => unawaited(vm.deleteThread(id)),
                    onNewChat: () => unawaited(vm.createNewChat.execute()),
                    onOpenApp: widget.onOpenApp,
                    onOpenSettings: widget.onOpenSettings,
                    onToggleTheme: widget.onToggleTheme,
                    onToggleCompanion: widget.onToggleCompanion,
                    onOpenConsole: widget.onOpenConsole,
                  ),
                  Expanded(child: chatSheet),
                ],
              ),
            );
          },
        );
      },
    );
  }

  Widget _buildHeader(IcThemeData t, ChatViewModel vm) {
    final rawTitle = vm.page?.title.trim() ?? '';
    final headerTitle =
        vm.messages.isEmpty || rawTitle.isEmpty || rawTitle == 'New chat'
        ? 'IntoChat'
        : rawTitle;
    return Container(
      height: 52,
      padding: EdgeInsets.symmetric(horizontal: t.space.p20),
      decoration: BoxDecoration(
        border: Border(bottom: BorderSide(color: t.colors.border)),
      ),
      child: Row(
        spacing: t.space.p10,
        children: [
          Expanded(
            child: Text(
              headerTitle,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: t.type.h3,
            ),
          ),
          IcButton(
            semanticsId: 'chat/btn:call-ino',
            label: _voiceCallOpen ? 'In Voice Call' : 'Call Ino',
            icon: _voiceCallOpen ? 'phone-off' : 'phone',
            tone: _voiceCallOpen
                ? IcButtonTone.primary
                : IcButtonTone.secondary,
            size: IcControlSize.sm,
            onPressed: () => setState(() => _voiceCallOpen = !_voiceCallOpen),
          ),
        ],
      ),
    );
  }

  Widget _buildErrorBanner(IcThemeData t, ChatViewModel vm) => Container(
    padding: EdgeInsets.symmetric(
      horizontal: t.space.p20,
      vertical: t.space.p8,
    ),
    decoration: BoxDecoration(
      color: t.colors.faultSoft,
      border: Border(bottom: BorderSide(color: t.colors.fault)),
    ),
    child: Row(
      spacing: t.space.p10,
      children: [
        const IcStatusPill(label: 'Error', tone: IcStatusTone.fault),
        Expanded(
          child: Text(
            vm.errorMessage ?? '',
            maxLines: 2,
            overflow: TextOverflow.ellipsis,
            style: t.type.caption.copyWith(color: t.colors.ink),
          ),
        ),
        IcButton(
          label: 'Dismiss',
          size: IcControlSize.sm,
          tone: IcButtonTone.ghost,
          onPressed: vm.clearError,
        ),
      ],
    ),
  );

  Widget _buildTimeline(IcThemeData t, ChatViewModel vm) {
    if (vm.loadHistory.hasError && vm.messages.isEmpty) {
      return IcEmptyState(
        title: 'Reconnecting to IntoChat',
        body: 'Your local brain is still starting up.',
        actions: [
          IcButton(
            label: 'Try again',
            tone: IcButtonTone.primary,
            onPressed: () => unawaited(vm.loadHistory.execute()),
          ),
        ],
      );
    }
    if (vm.messages.isEmpty && !vm.isStreaming) {
      return Center(
        child: Padding(
          padding: EdgeInsets.all(t.space.p24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            spacing: t.space.p14,
            children: [
              const IcLottie(
                asset: 'assets/lottie/mascots/ino/ino_idle.json',
                width: 72,
                height: 72,
                semanticsLabel: 'Ino idle',
              ),
              Text('What do you need?', style: t.type.display),
              Text(
                'Powered by IntoChat Inference — ask anything, attach files, or call Ino.',
                textAlign: TextAlign.center,
                style: t.type.bodyMuted,
              ),
            ],
          ),
        ),
      );
    }
    return ListView(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p24,
        vertical: t.space.p20,
      ),
      children: [
        Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 720),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p16,
              children: [
                for (final msg in vm.messages)
                  ChatMessageBubble(message: msg, onOpenApp: widget.onOpenApp),
                if (vm.isStreaming)
                  ChatStreamingTurnView(
                    thinking: vm.streamThinking,
                    tools: vm.streamTools,
                    text: vm.streamText,
                    progress: vm.activeProgress,
                  ),
              ],
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildComposer(IcThemeData t, ChatViewModel vm) => Padding(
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
            if (_voiceCallOpen)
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
                onEndCall: () => setState(() => _voiceCallOpen = false),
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
            Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p12,
                vertical: t.space.p8,
              ),
              decoration: BoxDecoration(
                color: t.colors.vellumPill,
                borderRadius: BorderRadius.circular(t.radii.cardV81),
                border: Border.all(color: t.colors.borderStrong),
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
                          onPressed: () => setState(
                            () => _routingMenuOpen = !_routingMenuOpen,
                          ),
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
                              onPressed: () => setState(
                                () => _routingMenuOpen = !_routingMenuOpen,
                              ),
                            ),
                          ],
                        ),
                      Expanded(
                        child: IcTextBox(
                          semanticsId: 'chat/textbox:prompt',
                          controller: _composer,
                          placeholder: 'Ask IntoChat anything…',
                          onSubmitted: (_) => _submit(),
                        ),
                      ),
                      IcIconButton(
                        semanticsId: 'chat/btn:voice-mode',
                        icon: _voiceCallOpen ? 'phone-off' : 'mic',
                        tooltip: _voiceCallOpen
                            ? 'End voice call'
                            : 'Talk to Ino (Voice Mode)',
                        size: 32,
                        onPressed: () =>
                            setState(() => _voiceCallOpen = !_voiceCallOpen),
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
                          onPressed: _submit,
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
